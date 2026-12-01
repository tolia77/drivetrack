using DriveTrack.Application.Common;
using DriveTrack.Application.Common.Errors;
using DriveTrack.Application.Common.Locations;
using DriveTrack.Application.Deliveries;
using DriveTrack.Application.Deliveries.Proof;
using DriveTrack.Domain.Deliveries;

namespace DriveTrack.Application.Tests.Deliveries;

/// <summary>
/// The proof row commits before any asset is written and proofs are immutable, so these rules must
/// refuse illegal uploads, and accept legal ones, before anything is committed.
/// </summary>
public class ProofValidationTests
{
    private static readonly LocationInput Kyiv = new(50.4501, 30.5234);

    [Fact]
    public void The_minimum_capture_is_valid()
    {
        Assert.Empty(Failures(Capture()));
    }

    [Fact]
    public void A_capture_carrying_the_most_photographs_allowed_is_valid()
    {
        Assert.Empty(Failures(Capture(photos: ProofAssetRules.MaximumPhotos)));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void A_capture_with_no_recipient_is_refused_naming_the_field(string? recipient)
    {
        Assert.Contains(
            nameof(CaptureProofCommand.RecipientName),
            Failures(Capture(recipient: recipient)));
    }

    [Fact]
    public void A_recipient_name_wider_than_the_column_is_refused_before_the_commit()
    {
        Assert.Empty(Failures(Capture(
            recipient: new string('я', CaptureProofCommandValidator.RecipientNameMaximumLength))));

        Assert.Contains(
            nameof(CaptureProofCommand.RecipientName),
            Failures(Capture(
                recipient: new string(
                    'я',
                    CaptureProofCommandValidator.RecipientNameMaximumLength + 1))));
    }

    [Fact]
    public void A_capture_with_no_coordinates_is_refused_naming_the_location()
    {
        // No fallback to the dropoff point: it would record a place the hand-over did not happen.
        Assert.Contains(Failures(Capture(location: new LocationInput(null, null))), NamesTheLocation);

        // Built directly: the helper's null argument means "use the default".
        Assert.Contains(
            Failures(new CaptureProofCommand(
                "Олена Петренко",
                null,
                [
                    new ProofAssetUpload(ProofAssetKind.Signature, "image/png", 2048, Stream.Null),
                    new ProofAssetUpload(ProofAssetKind.Photo, "image/jpeg", 1024, Stream.Null),
                ])),
            NamesTheLocation);
    }

    [Fact]
    public void A_capture_whose_coordinates_are_off_the_map_is_refused()
    {
        Assert.Contains(Failures(Capture(location: new LocationInput(91, 30.5234))), NamesTheLocation);
    }

    private static bool NamesTheLocation(string field) =>
        field.StartsWith(nameof(CaptureProofCommand.CaptureLocation), StringComparison.Ordinal);

    [Fact]
    public void A_capture_with_no_signature_is_refused_under_the_pad_rather_than_the_picker()
    {
        Assert.Contains(nameof(ProofAssetKind.Signature), Failures(Capture(signatures: 0)));
    }

    [Fact]
    public void A_capture_carrying_two_signatures_is_refused()
    {
        Assert.Contains(nameof(ProofAssetKind.Signature), Failures(Capture(signatures: 2)));
    }

    [Fact]
    public void A_capture_with_no_photograph_is_refused()
    {
        Assert.Contains(nameof(CaptureProofCommand.Assets), Failures(Capture(photos: 0)));
    }

    [Fact]
    public void A_capture_carrying_more_photographs_than_allowed_is_refused()
    {
        Assert.Contains(
            nameof(CaptureProofCommand.Assets),
            Failures(Capture(photos: ProofAssetRules.MaximumPhotos + 1)));
    }

    [Fact]
    public void A_capture_with_no_assets_at_all_is_refused_rather_than_thrown_on()
    {
        // Must report, not throw: a NullReferenceException would be a 500 instead of a 422.
        Assert.Contains(
            nameof(CaptureProofCommand.Assets),
            Failures(new CaptureProofCommand("Олена Петренко", Kyiv, null)));
    }

    [Theory]
    [InlineData("application/pdf")]
    [InlineData("image/svg+xml")]
    [InlineData("text/plain")]
    [InlineData(null)]
    public void An_asset_of_a_type_a_proof_may_not_carry_is_refused_with_its_own_key(string? type)
    {
        Assert.Contains(
            nameof(ErrorCode.DELIVERY_PROOF_ASSET_TYPE_NOT_ALLOWED),
            Keys(Capture(photoContentType: type)));
    }

    [Theory]
    [InlineData("image/png")]
    [InlineData("image/jpeg")]
    [InlineData("image/webp")]
    [InlineData("IMAGE/PNG")]
    public void The_three_allowed_types_are_accepted_however_they_are_spelled(string type)
    {
        // MIME types are case-insensitive by specification.
        Assert.Empty(Failures(Capture(photoContentType: type)));
    }

    [Theory]
    [InlineData(0L)]
    [InlineData(ProofAssetRules.MaximumAssetBytes + 1)]
    public void An_asset_that_is_empty_or_oversized_is_refused_with_its_own_key(long length)
    {
        Assert.Contains(
            nameof(ErrorCode.DELIVERY_PROOF_ASSET_TOO_LARGE),
            Keys(Capture(photoLength: length)));
    }

    [Fact]
    public void An_asset_exactly_at_the_cap_is_accepted()
    {
        Assert.Empty(Failures(Capture(photoLength: ProofAssetRules.MaximumAssetBytes)));
    }

    private static string[] Failures(CaptureProofCommand command) =>
    [
        .. new CaptureProofCommandValidator()
            .Validate(command)
            .Errors
            .Select(failure => failure.PropertyName)
            .Distinct(StringComparer.Ordinal),
    ];

    private static string[] Keys(CaptureProofCommand command) =>
    [
        .. new CaptureProofCommandValidator()
            .Validate(command)
            .Errors
            .Select(failure => failure.ErrorMessage)
            .Distinct(StringComparer.Ordinal),
    ];

    // Stream.Null throughout: the validator judges declared length and type, never the bytes.
    private static CaptureProofCommand Capture(
        string? recipient = "Олена Петренко",
        LocationInput? location = null,
        int signatures = 1,
        int photos = 1,
        string? photoContentType = "image/jpeg",
        long photoLength = 1024)
    {
        var assets = new List<ProofAssetUpload>();

        for (var index = 0; index < signatures; index++)
        {
            assets.Add(new ProofAssetUpload(
                ProofAssetKind.Signature,
                "image/png",
                2048,
                Stream.Null));
        }

        for (var index = 0; index < photos; index++)
        {
            assets.Add(new ProofAssetUpload(
                ProofAssetKind.Photo,
                photoContentType,
                photoLength,
                Stream.Null));
        }

        return new CaptureProofCommand(recipient, location ?? Kyiv, assets);
    }
}
