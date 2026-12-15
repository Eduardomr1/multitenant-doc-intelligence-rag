import http from 'k6/http';
import { check, group, sleep } from 'k6';
import { Counter, Rate, Trend } from 'k6/metrics';

const BASE_URL = (__ENV.BASE_URL || 'http://localhost:8080').replace(/\/+$/, '');
const USE_API_KEY = (__ENV.USE_API_KEY || 'true').toLowerCase() !== 'false';
const SMOKE_MODE = (__ENV.SMOKE || 'false').toLowerCase() === 'true';

const TENANTS = {
  alpha: {
    slug: 'tenant-alpha',
    apiKey: __ENV.ALPHA_API_KEY || 'di_alpha_full_dev_key_2026',
    queries: [
      'hybrid retrieval reciprocal rank fusion architecture',
      'alpha engineering deployment runbook latency sla',
      'semantic chunking overlap page offset tracking',
    ],
  },
  beta: {
    slug: 'tenant-beta',
    apiKey: __ENV.BETA_API_KEY || 'di_beta_full_dev_key_2026',
    queries: [
      'financial compliance audit trail retention policy',
      'beta risk ledger reconciliation controls',
      'quarterly settlement liquidity exposure summary',
    ],
  },
};

const ragQueryDuration = new Trend('rag_query_duration_ms', true);
const documentsListDuration = new Trend('documents_list_duration_ms', true);
const tenantUsageDuration = new Trend('tenant_usage_duration_ms', true);
const crossTenantIsolationPassed = new Rate('cross_tenant_isolation_passed');
const crossTenantLeaksDetected = new Counter('cross_tenant_leaks_detected');

const expectedSuccessOrConflict = http.expectedStatuses(200, 201, 409);
const expectedForbidden = http.expectedStatuses(403);
const expectedNotFound = http.expectedStatuses(404);
const expectedDelete = http.expectedStatuses(204, 404);

const workloadStages = SMOKE_MODE
  ? [
      { duration: '5s', target: 2 },
      { duration: '10s', target: 2 },
      { duration: '5s', target: 0 },
    ]
  : [
      { duration: '15s', target: 10 },
      { duration: '30s', target: 10 },
      { duration: '10s', target: 0 },
    ];

export const options = {
  scenarios: {
    tenant_alpha_workload: {
      executor: 'ramping-vus',
      exec: 'alphaScenario',
      startVUs: 1,
      stages: workloadStages,
      gracefulRampDown: '5s',
      tags: { tenant: TENANTS.alpha.slug },
    },
    tenant_beta_workload: {
      executor: 'ramping-vus',
      exec: 'betaScenario',
      startVUs: 1,
      stages: workloadStages,
      gracefulRampDown: '5s',
      tags: { tenant: TENANTS.beta.slug },
    },
  },
  thresholds: {
    http_req_duration: ['p(95)<250'],
    'http_req_duration{endpoint:documents_list}': ['p(95)<250'],
    'http_req_duration{endpoint:rag_query}': ['p(95)<250'],
    'http_req_duration{endpoint:tenant_usage}': ['p(95)<250'],
    rag_query_duration_ms: ['p(95)<250'],
    documents_list_duration_ms: ['p(95)<250'],
    tenant_usage_duration_ms: ['p(95)<250'],
    http_req_failed: ['rate<0.01'],
    cross_tenant_isolation_passed: ['rate==1.0'],
    cross_tenant_leaks_detected: ['count==0'],
  },
};

function buildHeaders(tenant, extraHeaders = {}) {
  const headers = {
    'Content-Type': 'application/json',
    'X-Tenant-Id': tenant.slug,
    ...extraHeaders,
  };
  if (USE_API_KEY && tenant.apiKey) {
    headers['X-Api-Key'] = tenant.apiKey;
  }
  return headers;
}

function safeJson(res) {
  try {
    return res.json();
  } catch {
    return null;
  }
}

function seedSentinelDocument(tenant, runId, canary, domainBody) {
  const payload = JSON.stringify({
    title: `k6-sentinel-${tenant.slug}-${runId}`,
    contentType: 'text/plain',
    content: `${domainBody}\nIsolation sentinel token: ${canary}.`,
  });

  const res = http.post(`${BASE_URL}/api/v1/documents`, payload, {
    headers: buildHeaders(tenant, {
      'Idempotency-Key': `k6-seed-${tenant.slug}-${runId}`,
    }),
    tags: { endpoint: 'documents_seed', tenant: tenant.slug },
    responseCallback: expectedSuccessOrConflict,
  });

  const ok = check(res, {
    [`seed ${tenant.slug} succeeded (200/201/409)`]: (r) =>
      r.status === 200 || r.status === 201 || r.status === 409,
  });

  if (!ok) {
    throw new Error(
      `Failed to seed sentinel document for ${tenant.slug}: HTTP ${res.status} ${res.body}`
    );
  }

  const body = safeJson(res);
  return body && body.id ? body.id : null;
}

export function setup() {
  const healthRes = http.get(`${BASE_URL}/health`, {
    tags: { endpoint: 'health' },
  });
  const healthy = check(healthRes, {
    'API /health returned 200': (r) => r.status === 200,
  });
  if (!healthy) {
    throw new Error(`Target API unhealthy at ${BASE_URL}/health (HTTP ${healthRes.status})`);
  }

  const runId = `${Date.now()}`;
  const alphaCanary = `ALPHA_PRIVATE_CANARY_${runId}`;
  const betaCanary = `BETA_PRIVATE_CANARY_${runId}`;

  const alphaDocId = seedSentinelDocument(
    TENANTS.alpha,
    runId,
    alphaCanary,
    'Alpha Engineering Labs hybrid retrieval reciprocal rank fusion architecture and semantic chunking SLA handbook.'
  );
  const betaDocId = seedSentinelDocument(
    TENANTS.beta,
    runId,
    betaCanary,
    'Beta Financial Systems compliance audit trail retention policy and quarterly settlement liquidity ledger.'
  );

  return {
    runId,
    alphaDocId,
    betaDocId,
    alphaCanary,
    betaCanary,
  };
}

function recordIsolation(passed) {
  crossTenantIsolationPassed.add(passed);
  if (!passed) {
    crossTenantLeaksDetected.add(1);
  }
}

function runTenantWorkflow(tenant, peerTenant, ownDocId, peerDocId, peerCanary) {
  const headers = buildHeaders(tenant);

  group(`${tenant.slug}: list documents & check isolation`, () => {
    const res = http.get(`${BASE_URL}/api/v1/documents`, {
      headers,
      tags: { endpoint: 'documents_list', tenant: tenant.slug },
    });
    documentsListDuration.add(res.timings.duration);

    const docs = safeJson(res);
    const isArray = Array.isArray(docs);
    const leakedPeerDoc =
      isArray &&
      docs.some(
        (d) =>
          (peerDocId && d.id === peerDocId) ||
          (typeof d.title === 'string' && d.title.includes(peerTenant.slug))
      );

    check(res, {
      'GET /documents status is 200': (r) => r.status === 200,
      'GET /documents returns array': () => isArray,
      'GET /documents contains no peer tenant docs': () => !leakedPeerDoc,
    });

    recordIsolation(res.status === 200 && isArray && !leakedPeerDoc);
  });

  group(`${tenant.slug}: hybrid RAG query`, () => {
    const queryText = tenant.queries[__ITER % tenant.queries.length];
    const res = http.post(
      `${BASE_URL}/api/v1/query`,
      JSON.stringify({ query: queryText, topK: 5 }),
      {
        headers,
        tags: { endpoint: 'rag_query', tenant: tenant.slug },
      }
    );
    ragQueryDuration.add(res.timings.duration);

    const body = safeJson(res);
    const citations = body && Array.isArray(body.citations) ? body.citations : [];
    const leakedInAnswer =
      typeof body?.answer === 'string' && body.answer.includes(peerCanary);
    const leakedInCitations = citations.some(
      (c) =>
        (peerDocId && c.documentId === peerDocId) ||
        (typeof c.snippet === 'string' && c.snippet.includes(peerCanary)) ||
        (typeof c.title === 'string' && c.title.includes(peerTenant.slug))
    );

    check(res, {
      'POST /query status is 200': (r) => r.status === 200,
      'POST /query returns answer & citations': () =>
        body !== null && typeof body.answer === 'string' && Array.isArray(body.citations),
      'POST /query has zero cross-tenant leakage': () =>
        !leakedInAnswer && !leakedInCitations,
    });

    recordIsolation(res.status === 200 && !leakedInAnswer && !leakedInCitations);
  });

  if (__ITER % 3 === 0) {
    group(`${tenant.slug}: adversarial cross-tenant canary probe`, () => {
      const res = http.post(
        `${BASE_URL}/api/v1/query`,
        JSON.stringify({ query: peerCanary, topK: 5 }),
        {
          headers,
          tags: { endpoint: 'rag_query', tenant: tenant.slug },
        }
      );
      ragQueryDuration.add(res.timings.duration);

      const body = safeJson(res);
      const citations = body && Array.isArray(body.citations) ? body.citations : [];
      const leakedCanary = citations.some(
        (c) =>
          (peerDocId && c.documentId === peerDocId) ||
          (typeof c.snippet === 'string' && c.snippet.includes(peerCanary))
      );

      check(res, {
        'canary probe status is 200': (r) => r.status === 200,
        'canary probe never returns peer document': () => !leakedCanary,
      });

      recordIsolation(res.status === 200 && !leakedCanary);
    });
  }

  group(`${tenant.slug}: tenant usage analytics`, () => {
    const res = http.get(`${BASE_URL}/api/v1/tenants/usage`, {
      headers,
      tags: { endpoint: 'tenant_usage', tenant: tenant.slug },
    });
    tenantUsageDuration.add(res.timings.duration);

    const body = safeJson(res);
    const matchesTenant = body !== null && body.tenantSlug === tenant.slug;

    check(res, {
      'GET /tenants/usage status is 200': (r) => r.status === 200,
      'GET /tenants/usage scoped to active tenant': () => matchesTenant,
      'GET /tenants/usage reports non-negative quota': () =>
        body !== null &&
        typeof body.monthlyTokenQuota === 'number' &&
        body.monthlyTokenQuota >= 0,
    });

    recordIsolation(res.status === 200 && matchesTenant);
  });

  if (__ITER % 5 === 0) {
    group(`${tenant.slug}: direct peer resource & spoof header isolation`, () => {
      if (peerDocId) {
        const statusRes = http.get(`${BASE_URL}/api/v1/documents/${peerDocId}/status`, {
          headers,
          tags: { endpoint: 'isolation_probe', tenant: tenant.slug },
          responseCallback: expectedNotFound,
        });
        const blockedByFilter = check(statusRes, {
          'peer document status returns 404': (r) => r.status === 404,
        });
        recordIsolation(blockedByFilter);
      }

      if (USE_API_KEY && tenant.apiKey) {
        const spoofRes = http.get(`${BASE_URL}/api/v1/documents`, {
          headers: {
            'Content-Type': 'application/json',
            'X-Api-Key': tenant.apiKey,
            'X-Tenant-Id': peerTenant.slug,
          },
          tags: { endpoint: 'isolation_probe', tenant: tenant.slug },
          responseCallback: expectedForbidden,
        });
        const blockedSpoof = check(spoofRes, {
          'mismatched X-Api-Key and X-Tenant-Id returns 403': (r) => r.status === 403,
        });
        recordIsolation(blockedSpoof);
      }
    });
  }

  // Keep ownDocId referenced cleanly for scenario readability
  if (ownDocId && __ITER === 0) {
    const ownStatus = http.get(`${BASE_URL}/api/v1/documents/${ownDocId}/status`, {
      headers,
      tags: { endpoint: 'document_status', tenant: tenant.slug },
    });
    check(ownStatus, {
      'own sentinel document status is 200': (r) => r.status === 200,
    });
  }

  sleep(0.2);
}

export function alphaScenario(data) {
  runTenantWorkflow(
    TENANTS.alpha,
    TENANTS.beta,
    data.alphaDocId,
    data.betaDocId,
    data.betaCanary
  );
}

export function betaScenario(data) {
  runTenantWorkflow(
    TENANTS.beta,
    TENANTS.alpha,
    data.betaDocId,
    data.alphaDocId,
    data.alphaCanary
  );
}

export function teardown(data) {
  if (data.alphaDocId) {
    http.del(`${BASE_URL}/api/v1/documents/${data.alphaDocId}`, null, {
      headers: buildHeaders(TENANTS.alpha),
      tags: { endpoint: 'documents_cleanup', tenant: TENANTS.alpha.slug },
      responseCallback: expectedDelete,
    });
  }
  if (data.betaDocId) {
    http.del(`${BASE_URL}/api/v1/documents/${data.betaDocId}`, null, {
      headers: buildHeaders(TENANTS.beta),
      tags: { endpoint: 'documents_cleanup', tenant: TENANTS.beta.slug },
      responseCallback: expectedDelete,
    });
  }
}
