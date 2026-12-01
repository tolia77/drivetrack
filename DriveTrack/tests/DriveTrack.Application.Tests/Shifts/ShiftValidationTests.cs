using DriveTrack.Application.Common;
using DriveTrack.Application.Common.Errors;
using DriveTrack.Application.Shifts;
using DriveTrack.Domain.Drivers;
using DriveTrack.Domain.Shifts;

namespace DriveTrack.Application.Tests.Shifts;

public class ShiftValidationTests
{
    private static readonly DateTimeOffset Start = new(2026, 9, 7, 8, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task A_window_that_ends_after_it_starts_is_accepted()
    {
        await new CreateShiftCommandValidator().EnsureValidAsync(
            Command(Start, Start.AddHours(8)),
            TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task A_shift_that_has_not_ended_is_accepted()
    {
        await new CreateShiftCommandValidator().EnsureValidAsync(
            Command(Start, endedAt: null),
            TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task A_window_that_ends_before_it_starts_is_refused_naming_the_end()
    {
        var failure = await Refused(Command(Start, Start.AddHours(-1)));

        Assert.Equal(ErrorCode.COMMON_VALIDATION_FAILED, failure.Code);
        Assert.Contains(
            nameof(CreateShiftCommand.EndedAt),
            failure.FieldErrors.Select(field => field.Field));
        Assert.Contains(
            nameof(ErrorCode.SHIFT_ENDED_BEFORE_STARTED),
            failure.FieldErrors.Select(field => field.MessageKey));
    }

    [Fact]
    public async Task A_shift_of_no_length_at_all_is_refused()
    {
        var failure = await Refused(Command(Start, Start));

        Assert.Contains(
            nameof(ErrorCode.SHIFT_ENDED_BEFORE_STARTED),
            failure.FieldErrors.Select(field => field.MessageKey));
    }

    [Fact]
    public async Task An_edit_that_moves_only_the_start_is_judged_on_the_window_it_produces()
    {
        var merged = new UpdateShiftCommand(
                Optional<DateTimeOffset>.Present(Start.AddHours(9)),
                Optional<DateTimeOffset>.Absent)
            .MergedOnto(Stored(Start, Start.AddHours(8)));

        var failure = await Refused(merged);

        Assert.Equal(ErrorCode.COMMON_VALIDATION_FAILED, failure.Code);
        Assert.Equal(
            [nameof(ShiftState.EndedAt), nameof(ShiftState.StartedAt)],
            failure.FieldErrors.Select(field => field.Field).Order(StringComparer.Ordinal).ToArray());
        Assert.Contains(
            nameof(ErrorCode.SHIFT_ENDED_BEFORE_STARTED),
            failure.FieldErrors.Select(field => field.MessageKey));
    }

    [Fact]
    public async Task An_edit_that_moves_only_the_end_is_judged_the_same_way()
    {
        var merged = new UpdateShiftCommand(
                Optional<DateTimeOffset>.Absent,
                Optional<DateTimeOffset>.Present(Start.AddHours(-1)))
            .MergedOnto(Stored(Start, Start.AddHours(8)));

        var failure = await Refused(merged);

        Assert.Equal(
            [nameof(ShiftState.EndedAt), nameof(ShiftState.StartedAt)],
            failure.FieldErrors.Select(field => field.Field).Order(StringComparer.Ordinal).ToArray());
    }

    [Fact]
    public async Task An_edit_that_moves_only_the_start_within_the_window_is_accepted()
    {
        var merged = new UpdateShiftCommand(
                Optional<DateTimeOffset>.Present(Start.AddMinutes(10)),
                Optional<DateTimeOffset>.Absent)
            .MergedOnto(Stored(Start, Start.AddHours(8)));

        await new ShiftStateValidator().EnsureValidAsync(
            merged,
            TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task An_edit_that_leaves_an_open_shift_open_is_accepted()
    {
        var merged = new UpdateShiftCommand(
                Optional<DateTimeOffset>.Present(Start.AddHours(1)),
                Optional<DateTimeOffset>.Absent)
            .MergedOnto(Stored(Start, endedAt: null));

        Assert.Null(merged.EndedAt);

        await new ShiftStateValidator().EnsureValidAsync(
            merged,
            TestContext.Current.CancellationToken);
    }

    [Fact]
    public void An_absent_field_leaves_the_stored_value_and_an_end_can_never_be_cleared()
    {
        // Optional<DateTimeOffset> has no "clear" case; this fails if someone widens it to DateTimeOffset?.
        var stored = Stored(Start, Start.AddHours(8));

        var untouched = new UpdateShiftCommand(
                Optional<DateTimeOffset>.Absent,
                Optional<DateTimeOffset>.Absent)
            .MergedOnto(stored);

        Assert.Equal(stored.StartedAt, untouched.StartedAt);
        Assert.Equal(stored.EndedAt, untouched.EndedAt);

        var moved = new UpdateShiftCommand(
                Optional<DateTimeOffset>.Absent,
                Optional<DateTimeOffset>.Present(Start.AddHours(9)))
            .MergedOnto(stored);

        Assert.Equal(Start.AddHours(9), moved.EndedAt);
    }

    [Fact]
    public async Task The_default_page_is_accepted_and_anything_outside_the_bounds_is_not()
    {
        var validator = new ListShiftsQueryValidator();
        var cancellationToken = TestContext.Current.CancellationToken;

        await validator.EnsureValidAsync(
            new ListShiftsQuery(0, ListShiftsQueryValidator.MaximumLimit, null),
            cancellationToken);

        await validator.EnsureValidAsync(
            new ListShiftsQuery(0, 10, 7),
            cancellationToken);

        Assert.NotEmpty(validator.Validate(new ListShiftsQuery(-1, 10, null)).Errors);
        Assert.NotEmpty(validator.Validate(new ListShiftsQuery(0, 0, null)).Errors);
        Assert.NotEmpty(validator
            .Validate(new ListShiftsQuery(0, ListShiftsQueryValidator.MaximumLimit + 1, null))
            .Errors);
    }

    private static CreateShiftCommand Command(DateTimeOffset startedAt, DateTimeOffset? endedAt) =>
        new(new DriverId(4), startedAt, endedAt);

    private static Shift Stored(DateTimeOffset startedAt, DateTimeOffset? endedAt) =>
        new()
        {
            Id = 11,
            DriverId = new DriverId(4),
            StartedAt = startedAt,
            EndedAt = endedAt,
        };

    private static async Task<ValidationException> Refused(CreateShiftCommand command) =>
        await Assert.ThrowsAsync<ValidationException>(
            () => new CreateShiftCommandValidator().EnsureValidAsync(
                command,
                TestContext.Current.CancellationToken));

    private static async Task<ValidationException> Refused(ShiftState state) =>
        await Assert.ThrowsAsync<ValidationException>(
            () => new ShiftStateValidator().EnsureValidAsync(
                state,
                TestContext.Current.CancellationToken));
}
