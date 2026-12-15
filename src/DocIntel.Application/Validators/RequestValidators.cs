using DocIntel.Application.Contracts;
using FluentValidation;

namespace DocIntel.Application.Validators;

public sealed class IngestDocumentRequestValidator : AbstractValidator<IngestDocumentRequest>
{
    private static readonly HashSet<string> AllowedContentTypes = new(StringComparer.OrdinalIgnoreCase)
    {
        "text/plain",
        "text/markdown",
        "text/x-markdown",
        "application/json",
        "text/csv",
        "text/tab-separated-values",
        "text/tsv"
    };

    public IngestDocumentRequestValidator()
    {
        RuleFor(x => x.Title)
            .NotEmpty().WithMessage("Document title is required.")
            .MaximumLength(300).WithMessage("Document title cannot exceed 300 characters.");

        RuleFor(x => x.Content)
            .NotEmpty().WithMessage("Document content is required.")
            .MaximumLength(500_000).WithMessage("Document content exceeds the 500,000 character limit.");

        RuleFor(x => x.ContentType)
            .NotEmpty()
            .Must(ct => AllowedContentTypes.Contains(ct))
            .WithMessage("ContentType must be one of: text/plain, text/markdown, application/json, text/csv, text/tab-separated-values.");

        RuleFor(x => x.Category)
            .MaximumLength(100)
            .When(x => x.Category is not null);

        RuleFor(x => x.SourceUri)
            .MaximumLength(500)
            .When(x => x.SourceUri is not null);
    }
}

public sealed class QueryRequestValidator : AbstractValidator<QueryRequest>
{
    public QueryRequestValidator()
    {
        RuleFor(x => x.Query)
            .NotEmpty().WithMessage("Query text is required.")
            .MaximumLength(2000).WithMessage("Query text cannot exceed 2000 characters.");

        RuleFor(x => x.TopK)
            .InclusiveBetween(1, 20).WithMessage("TopK must be between 1 and 20.");

        RuleFor(x => x.VectorWeight)
            .InclusiveBetween(0.0, 10.0);

        RuleFor(x => x.Bm25Weight)
            .InclusiveBetween(0.0, 10.0);

        RuleFor(x => x)
            .Must(x => x.VectorWeight > 0 || x.Bm25Weight > 0)
            .WithMessage("At least one of VectorWeight or Bm25Weight must be greater than zero.");
    }
}

public sealed class CreateTenantAdminRequestValidator : AbstractValidator<CreateTenantAdminRequest>
{
    public CreateTenantAdminRequestValidator()
    {
        RuleFor(x => x.Slug)
            .NotEmpty()
            .MaximumLength(64)
            .Matches("^[a-z0-9-]+$").WithMessage("Tenant slug must contain only lowercase letters, numbers, and hyphens.");

        RuleFor(x => x.Name)
            .NotEmpty()
            .MaximumLength(200);

        RuleFor(x => x.MonthlyTokenQuota)
            .GreaterThan(0);
    }
}

public sealed class UpdateTenantQuotaRequestValidator : AbstractValidator<UpdateTenantQuotaRequest>
{
    public UpdateTenantQuotaRequestValidator()
    {
        RuleFor(x => x.MonthlyTokenQuota)
            .GreaterThan(0);
    }
}
