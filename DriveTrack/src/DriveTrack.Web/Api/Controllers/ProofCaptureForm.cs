using System.Globalization;
using DriveTrack.Application.Common;
using DriveTrack.Application.Common.Locations;
using DriveTrack.Application.Deliveries;
using DriveTrack.Application.Deliveries.Proof;
using DriveTrack.Domain.Deliveries;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

namespace DriveTrack.Web.Api.Controllers;

// The one place IFormFile is named, so it stays out of Application. Nothing is validated here.
public sealed class ProofCaptureForm
{
    [FromForm]
    public string? RecipientName { get; set; }

    // Bound as text and parsed invariantly: form values bind under uk-UA, whose decimal separator is
    // a comma. Nullable so an omitted coordinate is absent rather than 0.
    [FromForm]
    public string? Latitude { get; set; }

    [FromForm]
    public string? Longitude { get; set; }

    [FromForm]
    public IFormFile? Signature { get; set; }

    [FromForm]
    public IFormFileCollection? Photos { get; set; }

    // Lengths and types are the declared ones: measuring a forward-only stream would consume it.
    public CaptureProofCommand ToCommand()
    {
        var assets = new List<ProofAssetUpload>();

        if (Signature is { } signature)
        {
            assets.Add(Upload(ProofAssetKind.Signature, signature));
        }

        foreach (var photo in Photos ?? (IReadOnlyList<IFormFile>)[])
        {
            assets.Add(Upload(ProofAssetKind.Photo, photo));
        }

        return new CaptureProofCommand(
            RecipientName,
            new LocationInput(Coordinate(Latitude), Coordinate(Longitude)),
            assets);
    }

    private static ProofAssetUpload Upload(ProofAssetKind kind, IFormFile file) =>
        new(kind, file.ContentType, file.Length, file.OpenReadStream());

    // Unparseable text answers null, so the validator refuses it with a 422 rather than a 500.
    private static double? Coordinate(string? value) =>
        double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var parsed)
            ? parsed
            : null;
}
