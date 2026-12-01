using DriveTrack.Application.Common;
using DriveTrack.Application.Common.Locations;
using DriveTrack.Application.Deliveries;
using DriveTrack.Domain.Clients;
using DriveTrack.Domain.Common;
using DriveTrack.Domain.Deliveries;
using DriveTrack.Domain.Drivers;
using FluentValidation;

namespace DriveTrack.Application.Tests.Deliveries;

public class DeliveryValidationTests
{
    private static readonly DateTimeOffset Noon = new(2026, 9, 7, 12, 0, 0, TimeSpan.Zero);

    private static readonly LocationInput Kyiv = new(50.4501, 30.5234);

    private static readonly LocationInput Lviv = new(49.8397, 24.0297);

    [Fact]
    public void The_minimum_delivery_is_valid()
    {
        Assert.Empty(Failures(Create()));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void A_weight_that_is_not_positive_is_refused_naming_the_field(decimal weight)
    {
        Assert.Contains(
            nameof(CreateDeliveryCommand.PackageWeightKg),
            Failures(Create(weight: weight)));
    }

    [Fact]
    public void A_weight_wider_than_the_column_is_refused_before_the_commit()
    {
        // numeric(10, 3) overflows rather than truncates, and an overflow at commit is a 500.
        Assert.Contains(
            nameof(CreateDeliveryCommand.PackageWeightKg),
            Failures(Create(weight: 10_000_000m)));
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData(null)]
    public void Blank_package_details_are_refused(string? details)
    {
        Assert.Contains(
            nameof(CreateDeliveryCommand.PackageDetails),
            Failures(Create(details: details)));
    }

    [Fact]
    public void Package_details_longer_than_the_column_are_refused()
    {
        Assert.Contains(
            nameof(CreateDeliveryCommand.PackageDetails),
            Failures(Create(details: new string('x', 1001))));
    }

    [Fact]
    public void Notes_longer_than_the_column_are_refused_and_shorter_ones_are_not()
    {
        Assert.Contains(
            nameof(CreateDeliveryCommand.DeliveryNotes),
            Failures(Create(notes: new string('x', 1001))));

        Assert.Empty(Failures(Create(notes: new string('x', 1000))));
    }

    [Fact]
    public void An_inverted_window_is_refused()
    {
        Assert.Contains(
            nameof(CreateDeliveryCommand.WindowLatestAt),
            Failures(Create(earliest: Noon.AddHours(2), latest: Noon)));
    }

    [Fact]
    public void A_window_whose_bounds_are_equal_is_refused()
    {
        // Strict inequality: a `<=` here would pass every other case.
        Assert.Contains(
            nameof(CreateDeliveryCommand.WindowLatestAt),
            Failures(Create(earliest: Noon, latest: Noon)));
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(false, false)]
    public void Either_bound_may_stand_alone_and_both_may_be_absent(bool earliest, bool latest)
    {
        Assert.Empty(Failures(Create(
            earliest: earliest ? Noon : null,
            latest: latest ? Noon.AddHours(2) : null)));
    }

    [Fact]
    public void An_ordered_window_is_accepted()
    {
        Assert.Empty(Failures(Create(earliest: Noon, latest: Noon.AddHours(2))));
    }

    [Theory]
    [InlineData(null)]
    [InlineData(91d)]
    [InlineData(-91d)]
    [InlineData(double.NaN)]
    public void A_pickup_latitude_outside_the_map_is_refused_naming_the_location(double? latitude)
    {
        // Not thrown from MapLocation's constructor, which would become a 500 during binding. NaN fails
        // every comparison, so a range written as two negations would let it through.
        var failures = Failures(Create(pickup: new LocationInput(latitude, 30.5234)));

        Assert.Contains(failures, failure =>
            failure.StartsWith(nameof(CreateDeliveryCommand.Pickup), StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(null)]
    [InlineData(181d)]
    [InlineData(-181d)]
    [InlineData(double.NaN)]
    public void A_dropoff_longitude_outside_the_map_is_refused_naming_the_location(double? longitude)
    {
        var failures = Failures(Create(dropoff: new LocationInput(49.8397, longitude)));

        Assert.Contains(failures, failure =>
            failure.StartsWith(nameof(CreateDeliveryCommand.Dropoff), StringComparison.Ordinal));
    }

    [Fact]
    public void A_missing_location_is_refused_once_by_name()
    {
        // A child validator is skipped for a null property, so only the presence rule reports this.
        var command = new CreateDeliveryCommand(
            null,
            Lviv,
            "Одна палета",
            12.5m,
            null,
            null,
            null,
            null,
            null);

        Assert.Equal(new[] { nameof(CreateDeliveryCommand.Pickup) }, Failures(command));
    }

    [Fact]
    public void The_minimum_request_is_valid()
    {
        Assert.Empty(Failures(Request()));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void A_requested_weight_that_is_not_positive_is_refused_naming_the_field(decimal weight)
    {
        Assert.Contains(
            nameof(RequestDeliveryCommand.PackageWeightKg),
            Failures(Request(weight: weight)));
    }

    [Fact]
    public void A_requested_weight_wider_than_the_column_is_refused_before_the_commit()
    {
        Assert.Contains(
            nameof(RequestDeliveryCommand.PackageWeightKg),
            Failures(Request(weight: CreateDeliveryCommandValidator.PackageWeightMaximum + 0.001m)));
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData(null)]
    public void Blank_requested_package_details_are_refused(string? details)
    {
        Assert.Contains(
            nameof(RequestDeliveryCommand.PackageDetails),
            Failures(Request(details: details)));
    }

    [Fact]
    public void Requested_package_details_longer_than_the_column_are_refused()
    {
        Assert.Contains(
            nameof(RequestDeliveryCommand.PackageDetails),
            Failures(Request(
                details: new string('я', CreateDeliveryCommandValidator.PackageDetailsMaximumLength + 1))));
    }

    [Fact]
    public void Requested_notes_longer_than_the_column_are_refused_and_the_longest_allowed_is_not()
    {
        Assert.Contains(
            nameof(RequestDeliveryCommand.DeliveryNotes),
            Failures(Request(
                notes: new string('я', CreateDeliveryCommandValidator.DeliveryNotesMaximumLength + 1))));

        Assert.Empty(Failures(Request(
            notes: new string('я', CreateDeliveryCommandValidator.DeliveryNotesMaximumLength))));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void An_absent_requested_note_is_accepted(string? notes)
    {
        Assert.Empty(Failures(Request(notes: notes)));
    }

    [Fact]
    public void A_request_with_no_pickup_is_refused_once_by_name()
    {
        var command = new RequestDeliveryCommand(null, Lviv, "Одна палета", 12.5m, null);

        Assert.Equal(new[] { nameof(RequestDeliveryCommand.Pickup) }, Failures(command));
    }

    [Fact]
    public void A_request_with_no_dropoff_is_refused_once_by_name()
    {
        var command = new RequestDeliveryCommand(Kyiv, null, "Одна палета", 12.5m, null);

        Assert.Equal(new[] { nameof(RequestDeliveryCommand.Dropoff) }, Failures(command));
    }

    [Fact]
    public void A_requested_coordinate_outside_the_map_is_refused_naming_the_location()
    {
        var failures = Failures(Request(pickup: new LocationInput(91, 30.5234)));

        Assert.Contains(failures, failure =>
            failure.StartsWith(nameof(RequestDeliveryCommand.Pickup), StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(null)]
    [InlineData(181d)]
    [InlineData(-181d)]
    [InlineData(double.NaN)]
    public void A_requested_dropoff_outside_the_map_is_refused_naming_the_location(double? longitude)
    {
        // Catches a dropoff rule pasted from the pickup's that still reads `command.Pickup!`.
        var failures = Failures(Request(dropoff: new LocationInput(49.8397, longitude)));

        Assert.Contains(failures, failure =>
            failure.StartsWith(nameof(RequestDeliveryCommand.Dropoff), StringComparison.Ordinal));
    }

    [Fact]
    public void An_absent_field_merges_to_what_the_row_already_holds()
    {
        var delivery = Stored();

        var merged = new UpdateDeliveryCommand(
            Optional<LocationInput>.Absent,
            Optional<LocationInput>.Absent,
            Optional<string>.Absent,
            Optional<decimal>.Absent,
            Optional<string?>.Absent,
            Optional<DateTimeOffset?>.Absent,
            Optional<DateTimeOffset?>.Absent,
            Optional<int?>.Absent,
            Optional<int?>.Absent).MergedOnto(delivery);

        Assert.Equal(delivery.PackageDetails, merged.PackageDetails.Value);
        Assert.Equal(delivery.PackageWeightKg, merged.PackageWeightKg.Value);
        Assert.Equal(delivery.DeliveryNotes, merged.DeliveryNotes.Value);
        Assert.Equal(delivery.WindowEarliestAt, merged.WindowEarliestAt.Value);
        Assert.Equal(delivery.WindowLatestAt, merged.WindowLatestAt.Value);
        Assert.Equal(delivery.DriverId?.Value, merged.DriverId.Value);
        Assert.Equal(delivery.ClientId?.Value, merged.ClientId.Value);

        Assert.Equal(delivery.PickupLocation.Latitude, merged.Pickup.Value!.Latitude!.Value);
        Assert.Equal(delivery.PickupLocation.Longitude, merged.Pickup.Value!.Longitude!.Value);
    }

    [Fact]
    public void A_present_null_clears_what_may_be_cleared()
    {
        var merged = Update(
            driverId: Optional<int?>.Present(null),
            clientId: Optional<int?>.Present(null),
            notes: Optional<string?>.Present(null),
            earliest: Optional<DateTimeOffset?>.Present(null),
            latest: Optional<DateTimeOffset?>.Present(null)).MergedOnto(Stored());

        Assert.Null(merged.DriverId.Value);
        Assert.Null(merged.ClientId.Value);
        Assert.Null(merged.DeliveryNotes.Value);
        Assert.Null(merged.WindowEarliestAt.Value);
        Assert.Null(merged.WindowLatestAt.Value);
    }

    [Fact]
    public void Every_field_of_a_merged_command_is_present()
    {
        var merged = Update().MergedOnto(Stored());

        Assert.True(merged.Pickup.HasValue);
        Assert.True(merged.Dropoff.HasValue);
        Assert.True(merged.PackageDetails.HasValue);
        Assert.True(merged.PackageWeightKg.HasValue);
        Assert.True(merged.DeliveryNotes.HasValue);
        Assert.True(merged.WindowEarliestAt.HasValue);
        Assert.True(merged.WindowLatestAt.HasValue);
        Assert.True(merged.DriverId.HasValue);
        Assert.True(merged.ClientId.HasValue);
    }

    [Fact]
    public void An_update_naming_only_the_weight_is_judged_on_the_merged_row()
    {
        var merged = Update(weight: Optional<decimal>.Present(20m)).MergedOnto(Stored());

        Assert.Empty(UpdateFailures(merged));
        Assert.Equal(20m, merged.PackageWeightKg.Value);
    }

    [Fact]
    public void An_update_that_would_invert_the_stored_window_is_refused()
    {
        var stored = Stored(earliest: Noon, latest: Noon.AddHours(2));

        var merged = Update(latest: Optional<DateTimeOffset?>.Present(Noon.AddHours(-1)))
            .MergedOnto(stored);

        Assert.Contains(nameof(UpdateDeliveryCommand.WindowLatestAt), UpdateFailures(merged));
    }

    [Fact]
    public void Clearing_one_stored_bound_leaves_the_other_valid()
    {
        var stored = Stored(earliest: Noon, latest: Noon.AddHours(2));

        var merged = Update(earliest: Optional<DateTimeOffset?>.Present(null)).MergedOnto(stored);

        Assert.Empty(UpdateFailures(merged));
    }

    [Fact]
    public void An_update_may_not_blank_the_package_details()
    {
        var merged = Update(details: Optional<string>.Present(string.Empty)).MergedOnto(Stored());

        Assert.Contains(nameof(UpdateDeliveryCommand.PackageDetails), UpdateFailures(merged));
    }

    [Fact]
    public void An_update_may_not_clear_a_location()
    {
        var merged = Update(pickup: Optional<LocationInput>.Present(null)).MergedOnto(Stored());

        Assert.Contains(nameof(UpdateDeliveryCommand.Pickup), UpdateFailures(merged));
    }

    [Fact]
    public void An_update_moving_a_point_off_the_map_is_refused()
    {
        var merged = Update(pickup: Optional<LocationInput>.Present(new LocationInput(91, 30.5234)))
            .MergedOnto(Stored());

        Assert.Contains(UpdateFailures(merged), failure =>
            failure.StartsWith(nameof(UpdateDeliveryCommand.Pickup), StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("\t\n")]
    public void A_standalone_note_with_nothing_in_it_is_refused_naming_the_field(string? note)
    {
        Assert.Contains(nameof(AddDeliveryNoteCommand.Note), NoteFailures(note));
    }

    [Fact]
    public void A_note_the_length_of_the_column_is_accepted_and_one_character_more_is_not()
    {
        Assert.Empty(NoteFailures(new string('я', 1000)));
        Assert.Contains(nameof(AddDeliveryNoteCommand.Note), NoteFailures(new string('я', 1001)));
    }

    [Fact]
    public void A_note_is_measured_the_way_it_is_stored()
    {
        var padded = "  " + new string('я', 1000) + "  ";

        Assert.Empty(NoteFailures(padded));
        Assert.Empty(StatusFailures(new ChangeDeliveryStatusCommand(DeliveryStatus.InTransit, padded)));
    }

    [Fact]
    public void A_status_change_that_names_no_status_is_refused_naming_the_field()
    {
        // Nullable so an omitted status is not bound to the enum's first member (Pending).
        Assert.Contains(
            nameof(ChangeDeliveryStatusCommand.Status),
            StatusFailures(new ChangeDeliveryStatusCommand(null, null)));
    }

    [Fact]
    public void A_status_the_enum_does_not_declare_is_refused_naming_the_field()
    {
        // The JSON reader accepts integers for enums, so undefined members reach the validator.
        Assert.Contains(
            nameof(ChangeDeliveryStatusCommand.Status),
            StatusFailures(new ChangeDeliveryStatusCommand((DeliveryStatus)42, null)));
    }

    [Fact]
    public void A_status_change_needs_no_note_at_all()
    {
        Assert.Empty(StatusFailures(new ChangeDeliveryStatusCommand(DeliveryStatus.InTransit, null)));
        Assert.Empty(StatusFailures(new ChangeDeliveryStatusCommand(DeliveryStatus.InTransit, "   ")));
    }

    [Fact]
    public void A_status_change_carrying_an_over_long_note_is_refused_naming_the_field()
    {
        Assert.Empty(StatusFailures(
            new ChangeDeliveryStatusCommand(DeliveryStatus.Failed, new string('я', 1000))));

        Assert.Contains(
            nameof(ChangeDeliveryStatusCommand.Note),
            StatusFailures(new ChangeDeliveryStatusCommand(DeliveryStatus.Failed, new string('я', 1001))));
    }

    [Theory]
    [InlineData(DeliveryStatus.Pending)]
    [InlineData(DeliveryStatus.InTransit)]
    [InlineData(DeliveryStatus.Delivered)]
    [InlineData(DeliveryStatus.Failed)]
    public void The_validator_judges_no_transition(DeliveryStatus status)
    {
        // Lifecycle legality is not validated here; the entity refuses it with a 409.
        Assert.Empty(StatusFailures(new ChangeDeliveryStatusCommand(status, null)));
    }

    [Theory]
    [InlineData(0, 100, true)]
    [InlineData(0, 1, true)]
    [InlineData(50, 100, true)]
    [InlineData(-1, 100, false)]
    [InlineData(0, 0, false)]
    [InlineData(0, 101, false)]
    public void The_paging_parameters_are_validated_before_a_query_is_built(
        int offset,
        int limit,
        bool valid)
    {
        var result = new ListDeliveriesQueryValidator()
            .Validate(new ListDeliveriesQuery(offset, limit));

        Assert.Equal(valid, result.IsValid);
    }

    private static CreateDeliveryCommand Create(
        LocationInput? pickup = null,
        LocationInput? dropoff = null,
        string? details = "Одна палета",
        decimal weight = 12.5m,
        string? notes = null,
        DateTimeOffset? earliest = null,
        DateTimeOffset? latest = null,
        int? driverId = null,
        int? clientId = null) =>
        new(
            pickup ?? Kyiv,
            dropoff ?? Lviv,
            details,
            weight,
            notes,
            earliest,
            latest,
            driverId,
            clientId);

    private static RequestDeliveryCommand Request(
        LocationInput? pickup = null,
        LocationInput? dropoff = null,
        string? details = "Одна палета",
        decimal weight = 12.5m,
        string? notes = null) =>
        new(pickup ?? Kyiv, dropoff ?? Lviv, details, weight, notes);

    private static UpdateDeliveryCommand Update(
        Optional<LocationInput> pickup = default,
        Optional<LocationInput> dropoff = default,
        Optional<string> details = default,
        Optional<decimal> weight = default,
        Optional<string?> notes = default,
        Optional<DateTimeOffset?> earliest = default,
        Optional<DateTimeOffset?> latest = default,
        Optional<int?> driverId = default,
        Optional<int?> clientId = default) =>
        new(pickup, dropoff, details, weight, notes, earliest, latest, driverId, clientId);

    private static Delivery Stored(
        DateTimeOffset? earliest = null,
        DateTimeOffset? latest = null) =>
        new()
        {
            Id = 1,
            DriverId = new DriverId(3),
            ClientId = new ClientId(4),
            PickupLocation = new Location(50.4501, 30.5234, "Київ", Noon),
            DropoffLocation = new Location(49.8397, 24.0297, null, null),
            PackageDetails = "Одна палета",
            PackageWeightKg = 12.5m,
            DeliveryNotes = "Подзвонити",
            WindowEarliestAt = earliest,
            WindowLatestAt = latest,

            CreatedAt = Noon,
        };

    private static string[] Failures(CreateDeliveryCommand command) =>
    [
        .. new CreateDeliveryCommandValidator()
            .Validate(command)
            .Errors
            .Select(failure => failure.PropertyName)
            .Distinct(StringComparer.Ordinal),
    ];

    private static string[] Failures(RequestDeliveryCommand command) =>
    [
        .. new RequestDeliveryCommandValidator()
            .Validate(command)
            .Errors
            .Select(failure => failure.PropertyName)
            .Distinct(StringComparer.Ordinal),
    ];

    private static string[] NoteFailures(string? note) =>
    [
        .. new AddDeliveryNoteCommandValidator()
            .Validate(new AddDeliveryNoteCommand(note))
            .Errors
            .Select(failure => failure.PropertyName)
            .Distinct(StringComparer.Ordinal),
    ];

    private static string[] StatusFailures(ChangeDeliveryStatusCommand command) =>
    [
        .. new ChangeDeliveryStatusCommandValidator()
            .Validate(command)
            .Errors
            .Select(failure => failure.PropertyName)
            .Distinct(StringComparer.Ordinal),
    ];

    private static string[] UpdateFailures(UpdateDeliveryCommand merged) =>
    [
        .. new UpdateDeliveryCommandValidator()
            .Validate(merged)
            .Errors
            .Select(failure => failure.PropertyName)
            .Distinct(StringComparer.Ordinal),
    ];
}
