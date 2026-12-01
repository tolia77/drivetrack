using DriveTrack.Application.Common;
using DriveTrack.Application.Common.Paging;
using DriveTrack.Application.Deliveries;
using DriveTrack.Application.Deliveries.Proof;
using DriveTrack.Domain.Deliveries;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace DriveTrack.Web.Api.Controllers;

// [Authorize] carries no roles on purpose: the service's access guard decides who may act.
[ApiController]
[Route("api/deliveries")]
[Authorize]
public sealed class DeliveriesController(
    IDeliveryService deliveries,
    IProofOfDeliveryService proofs) : ControllerBase
{
    [HttpGet]
    public Task<Paged<DeliverySummary>> ListAsync(
        [FromQuery] int? offset,
        [FromQuery] int? limit,
        [FromQuery] string? sort,
        [FromQuery] bool? desc,
        [FromQuery] string? driver,
        [FromQuery] string? client,
        [FromQuery] string? pickup,
        [FromQuery] string? dropoff,
        [FromQuery] string? packageDetails,
        [FromQuery] string? deliveryNotes,
        [FromQuery] DeliveryStatus? status,
        [FromQuery] DateOnly? createdFrom,
        [FromQuery] DateOnly? createdTo,
        [FromQuery] bool? overdue,
        CancellationToken cancellationToken) =>
        deliveries.ListAsync(
            new ListDeliveriesQuery(
                offset ?? 0,
                limit ?? ListDeliveriesQueryValidator.MaximumLimit,
                sort,
                desc ?? false,
                driver,
                client,
                pickup,
                dropoff,
                packageDetails,
                deliveryNotes,
                status,
                createdFrom,
                createdTo,
                overdue ?? false),
            cancellationToken);

    [HttpGet("mine")]
    public Task<Paged<AssignedDeliverySummary>> ListMineAsync(
        [FromQuery] int? offset,
        [FromQuery] int? limit,
        [FromQuery] string? sort,
        [FromQuery] bool? desc,
        [FromQuery] string? pickup,
        [FromQuery] string? dropoff,
        [FromQuery] string? packageDetails,
        [FromQuery] string? deliveryNotes,
        [FromQuery] DeliveryStatus? status,
        [FromQuery] DateOnly? createdFrom,
        [FromQuery] DateOnly? createdTo,
        [FromQuery] bool? overdue,
        CancellationToken cancellationToken) =>
        deliveries.ListMineAsync(
            new ListDeliveriesQuery(
                offset ?? 0,
                limit ?? ListDeliveriesQueryValidator.MaximumLimit,
                sort,
                desc ?? false,
                Pickup: pickup,
                Dropoff: dropoff,
                PackageDetails: packageDetails,
                DeliveryNotes: deliveryNotes,
                Status: status,
                CreatedFrom: createdFrom,
                CreatedTo: createdTo,
                OverdueOnly: overdue ?? false),
            cancellationToken);

    // The {id:int} constraint on the routes below keeps this literal segment from colliding with them.
    [HttpGet("places")]
    public Task<IReadOnlyList<PlaceMatch>> SearchPlacesAsync(
        [FromQuery] string? query,
        CancellationToken cancellationToken) =>
        deliveries.SearchPlacesAsync(new SearchPlacesQuery(query), cancellationToken);

    [HttpGet("{id:int}")]
    public Task<DeliverySummary> GetAsync(int id, CancellationToken cancellationToken) =>
        deliveries.GetAsync(id, cancellationToken);

    [HttpPost]
    public Task<DeliverySummary> CreateAsync(
        [FromBody] CreateDeliveryCommand command,
        CancellationToken cancellationToken) =>
        deliveries.CreateAsync(command, cancellationToken);

    [HttpPost("requests")]
    public Task<AssignedDeliverySummary> RequestAsync(
        [FromBody] RequestDeliveryCommand command,
        CancellationToken cancellationToken) =>
        deliveries.RequestAsync(command, cancellationToken);

    [HttpPut("{id:int}")]
    public Task<DeliverySummary> UpdateAsync(
        int id,
        [FromBody] UpdateDeliveryCommand command,
        CancellationToken cancellationToken) =>
        deliveries.UpdateAsync(id, command, cancellationToken);

    [HttpDelete("{id:int}")]
    public Task DeleteAsync(int id, CancellationToken cancellationToken) =>
        deliveries.DeleteAsync(id, cancellationToken);

    [HttpPost("{id:int}/status")]
    public Task<TimelineEntryView> ChangeStatusAsync(
        int id,
        [FromBody] ChangeDeliveryStatusCommand command,
        CancellationToken cancellationToken) =>
        deliveries.ChangeStatusAsync(id, command, cancellationToken);

    [HttpPost("{id:int}/timeline")]
    public Task<TimelineEntryView> AddNoteAsync(
        int id,
        [FromBody] AddDeliveryNoteCommand command,
        CancellationToken cancellationToken) =>
        deliveries.AddNoteAsync(id, command, cancellationToken);

    [HttpGet("{id:int}/timeline")]
    public Task<IReadOnlyList<TimelineEntryView>> ListTimelineAsync(
        int id,
        CancellationToken cancellationToken) =>
        deliveries.ListTimelineAsync(id, cancellationToken);

    // Limits come from ProofAssetRules so a legal photo is never refused by a framework 413.
    [HttpPost("{id:int}/proof")]
    [RequestSizeLimit(ProofAssetRules.MaximumRequestBytes)]
    [RequestFormLimits(
        MultipartBodyLengthLimit = ProofAssetRules.MaximumRequestBytes,
        ValueCountLimit = ProofAssetRules.MaximumPhotos + 8)]
    public Task<ProofOfDeliveryView> CaptureProofAsync(
        int id,
        [FromForm] ProofCaptureForm form,
        CancellationToken cancellationToken) =>
        proofs.CaptureAsync(id, form.ToCommand(), cancellationToken);

    [HttpGet("{id:int}/proof")]
    public Task<ProofOfDeliveryView> GetProofAsync(int id, CancellationToken cancellationToken) =>
        proofs.GetAsync(id, cancellationToken);
}
