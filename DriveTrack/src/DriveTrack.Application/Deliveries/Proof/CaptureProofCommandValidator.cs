using DriveTrack.Application.Common;
using DriveTrack.Application.Common.Errors;
using DriveTrack.Application.Common.Locations;
using DriveTrack.Domain.Deliveries;
using FluentValidation;

namespace DriveTrack.Application.Deliveries.Proof;

// Every rule runs before anything is stored: the row commits before the bytes, and no request path deletes.
public sealed class CaptureProofCommandValidator : AbstractValidator<CaptureProofCommand>
{
    public const int RecipientNameMaximumLength = 200;

    public CaptureProofCommandValidator()
    {
        RuleFor(command => command.RecipientName)
            .NotEmpty().WithMessage(nameof(ErrorCode.COMMON_FIELD_REQUIRED))
            .MaximumLength(RecipientNameMaximumLength)
                .WithMessage(nameof(ErrorCode.DELIVERY_RECIPIENT_NAME_TOO_LONG));

        RuleFor(command => command.CaptureLocation)
            .NotNull().WithMessage(nameof(ErrorCode.COMMON_FIELD_REQUIRED));

        // Separate rule: FluentValidation skips a child validator for a null property.
        RuleFor(command => command.CaptureLocation!)
            .SetValidator(new LocationInputValidator())
            .OverridePropertyName(nameof(CaptureProofCommand.CaptureLocation));

        // Cascade.Stop is load-bearing: Count() is 0 for a null set, so without it a missing set fails three rules.
        RuleFor(command => command.Assets)
            .Cascade(CascadeMode.Stop)
            .NotNull().WithMessage(nameof(ErrorCode.COMMON_FIELD_REQUIRED))
            .Must(assets => Count(assets, ProofAssetKind.Photo) >= 1)
                .WithMessage(nameof(ErrorCode.DELIVERY_PROOF_PHOTO_REQUIRED))
            .Must(assets => Count(assets, ProofAssetKind.Photo) <= ProofAssetRules.MaximumPhotos)
                .WithMessage(nameof(ErrorCode.DELIVERY_PROOF_TOO_MANY_PHOTOS));

        // Reported under its own name so the error renders beside the signature pad.
        RuleFor(command => command.Assets)
            .Must(assets => Count(assets, ProofAssetKind.Signature) == 1)
                .WithMessage(nameof(ErrorCode.DELIVERY_PROOF_SIGNATURE_REQUIRED))
            .OverridePropertyName(nameof(ProofAssetKind.Signature));

        RuleForEach(command => command.Assets)
            .Must(asset => ProofAssetRules.IsAllowedContentType(asset.ContentType))
                .WithMessage(nameof(ErrorCode.DELIVERY_PROOF_ASSET_TYPE_NOT_ALLOWED))
            .Must(asset => ProofAssetRules.IsAllowedLength(asset.Length))
                .WithMessage(nameof(ErrorCode.DELIVERY_PROOF_ASSET_TOO_LARGE));
    }

    // Null counts as none: NotNull already reports it, and throwing here would turn a 422 into a 500.
    private static int Count(IReadOnlyList<ProofAssetUpload>? assets, ProofAssetKind kind) =>
        assets?.Count(asset => asset.Kind == kind) ?? 0;
}
