namespace DriveTrack.Web.Components.Failures;

// Public because it types DtFailureBanner's [Parameter], which Razor generates as public.
public sealed record ScreenFailure(string? Field, string MessageKey);
