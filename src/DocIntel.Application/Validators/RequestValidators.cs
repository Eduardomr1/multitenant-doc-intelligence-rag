using DocIntel.Application.Contracts;
using FluentValidation;

namespace DocIntel.Application.Validators;

public sealed class IngestDocumentRequestValidator : AbstractValidator<IngestDocumentRequest>
{
    private static readonly HashSet<string> AllowedContentTypes = new(StringComparer.OrdinalIgnoreCase)
    {
        "text/plain",
        "text/markdown",
        "application/json"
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
            .WithMessage("ContentType must be one of: text/plain, text/markdown, application/json.");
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
    }
}
