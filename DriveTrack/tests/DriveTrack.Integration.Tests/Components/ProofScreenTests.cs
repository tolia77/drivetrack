using System.Text.RegularExpressions;
using DriveTrack.Application.Common;
using DriveTrack.Application.Common.Locations;
using DriveTrack.Application.Deliveries;
using DriveTrack.Application.Deliveries.Proof;
using DriveTrack.Domain.Accounts;
using DriveTrack.Domain.Deliveries;
using DriveTrack.Integration.Tests.Support;
using DriveTrack.Web.Components.Pages.Deliveries;
using DriveTrack.Web.Components.Pages.Deliveries.Proof;
using DriveTrack.Web.Components.Shared.DesignSystem;
using DriveTrack.Web.Components.Shared.Display;
using Microsoft.AspNetCore.Components.Forms;
using Microsoft.Extensions.DependencyInjection;

namespace DriveTrack.Integration.Tests.Components;

/// <summary>Static rendering dispatches no events, so the capture screen's predicates are lifted out and asserted directly.</summary>
public class ProofScreenTests
{
    private static readonly DateTimeOffset Noon = new(2026, 9, 7, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task A_dispatcher_is_shown_who_captured_the_proof()
    {
        var html = await RenderProofAsync(capturedByName: "Тарас Шевченко");

        Assert.Contains("Тарас Шевченко", html, StringComparison.Ordinal);
        Assert.Contains("Зафіксував", html, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_client_is_shown_no_capturer_at_all()
    {
        // The label too: "Зафіксував —" alone would still tell a client somebody exists.
        var html = await RenderProofAsync(capturedByName: null);

        Assert.DoesNotContain("Зафіксував", html, StringComparison.Ordinal);
        Assert.DoesNotContain("Шевченко", html, StringComparison.Ordinal);

        Assert.Contains("Олена Петренко", html, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Every_asset_is_fetched_from_the_authenticated_route()
    {
        // A presigned URL would hand the visibility decision to whoever copies the page source.
        var html = await RenderProofAsync(capturedByName: "Тарас Шевченко");

        Assert.Contains("src=\"/proof-assets/7\"", html, StringComparison.Ordinal);
        Assert.Contains("src=\"/proof-assets/8\"", html, StringComparison.Ordinal);
        Assert.DoesNotContain("://", html, StringComparison.Ordinal);
    }

    [Fact]
    public void The_asset_route_is_built_from_the_id_and_nothing_else()
    {
        Assert.Equal(
            "/proof-assets/42",
            Web.Components.Pages.Deliveries.Proof.ProofView.Source(new ProofAssetView(42, ProofAssetKind.Photo, "image/png")));
    }

    [Theory]
    [InlineData(UserRole.Driver, false, true)]
    [InlineData(UserRole.Driver, true, false)]
    [InlineData(UserRole.Client, false, false)]
    [InlineData(UserRole.Client, true, false)]
    [InlineData(UserRole.Dispatcher, false, false)]
    [InlineData(UserRole.Admin, false, false)]
    public void Only_a_driver_with_no_proof_yet_is_offered_the_capture_action(
        UserRole role,
        bool hasProof,
        bool expected)
    {
        Assert.Equal(
            expected,
            Web.Components.Pages.Deliveries.MyDeliveriesPage.OffersProofCapture(role, hasProof));
    }

    [Theory]
    [InlineData(1024L, false)]
    [InlineData(ProofAssetRules.MaximumAssetBytes, false)]
    [InlineData(ProofAssetRules.MaximumAssetBytes + 1, true)]
    [InlineData(0L, true)]
    public void An_unacceptable_photograph_reaches_the_validator_without_being_opened(
        long size,
        bool expectedEmpty)
    {
        // Too large or empty: an empty stream with the real size, so the validator answers 422 rather
        // than opening the file throwing IOException as a 500.
        var upload = Web.Components.Pages.Deliveries.Proof.ProofCapture.Photo(new StubBrowserFile(size));

        Assert.Equal(ProofAssetKind.Photo, upload.Kind);

        Assert.Equal(size, upload.Length);
        Assert.Equal("image/jpeg", upload.ContentType);
        Assert.Equal(expectedEmpty, ReferenceEquals(Stream.Null, upload.Content));
    }

    [Fact]
    public async Task The_capture_panel_names_the_parcel_it_is_being_filed_against()
    {
        var html = await RenderCaptureAsync(Parcel);

        // Decoded: the window's no-break spaces reach the markup as &#xA0;.
        var text = System.Net.WebUtility.HtmlDecode(SharedMarkup.TextOf(html));

        Assert.Contains("вул. Хрещатик, 22", text, StringComparison.Ordinal);
        Assert.Contains("Дві коробки", text, StringComparison.Ordinal);
        Assert.Contains(
            Web.Components.Shared.Display.CellText.Window(Parcel.WindowEarliestAt, Parcel.WindowLatestAt, TimeProvider.System),
            text,
            StringComparison.Ordinal);

        Assert.Contains("dt-status--transit", html, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_panel_given_no_summary_draws_no_card_rather_than_an_empty_one()
    {
        var html = await RenderCaptureAsync(summary: null);

        Assert.DoesNotContain("dt-proof-summary", html, StringComparison.Ordinal);

        Assert.Contains("dt-proof-form", html, StringComparison.Ordinal);
        Assert.Contains("dt-signature-pad", html, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_freshly_opened_pad_invites_a_signature_and_says_it_has_none()
    {
        var html = await RenderCaptureAsync(Parcel);
        var text = SharedMarkup.TextOf(html);

        Assert.Contains("Розпишіться", text, StringComparison.Ordinal);
        Assert.Contains("Порожньо", text, StringComparison.Ordinal);

        Assert.DoesNotContain("dt-signature-pad--signed", html, StringComparison.Ordinal);
        Assert.DoesNotContain("Підписано", text, StringComparison.Ordinal);

        Assert.Contains("dt-signature-clear", html, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(false, "")]
    [InlineData(true, "dt-signature-pad--signed")]
    public void The_frame_goes_solid_exactly_when_there_is_a_stroke_on_it(bool signed, string expected)
    {
        Assert.Equal(expected, Web.Components.Shared.DesignSystem.DtSignaturePad.Modifier(signed));
    }

    [Fact]
    public void The_pad_tells_dot_net_about_the_first_stroke_and_publishes_the_flag_it_keeps()
    {
        // Read as source: there is no JavaScript runner in this solution.
        var module = SharedMarkup.ReadShared("DtSignaturePad.razor.js");
        var component = SharedMarkup.ReadShared("DtSignaturePad.razor");

        // Matched on meaningful tokens, not layout, so a reformat does not break it.
        Assert.Matches(@"!\s*state\.marked", module);
        Assert.Matches(@"invokeMethodAsync\(\s*""NotifyMarkedAsync""", module);

        Assert.Matches(@"export\s+function\s+marked\s*\(", module);
        Assert.Matches(@"InvokeAsync<bool>\(\s*""marked""", component);

        // Without this, clear() leaves the flag set and the wiped drawing is still sent.
        Assert.Matches(@"state\.marked\s*=\s*false", ClearBody(module));

        // A wipe mid-stroke ends the stroke, or the next move draws from a point that is gone.
        Assert.Matches(@"state\.lastPoint\s*=\s*null", ClearBody(module));
        Assert.Matches(@"state\.drawing\s*=\s*false", ClearBody(module));

        Assert.Contains("[JSInvokable]", component, StringComparison.Ordinal);
        Assert.Matches(@"InvokeVoidAsync\(\s*""attach"",\s*_element,\s*_self\s*\)", component);
    }

    [Fact]
    public void A_bare_tap_does_not_mark_the_pad_only_the_first_ink_does()
    {
        // Marking on pointerdown made a bare tap send a transparent PNG.
        var module = SharedMarkup.ReadShared("DtSignaturePad.razor.js");

        var down = HandlerBody(module, "onDown");
        var move = HandlerBody(module, "onMove");

        Assert.DoesNotMatch(@"state\.marked\s*=\s*true", down);
        Assert.DoesNotContain("report(", down, StringComparison.Ordinal);

        Assert.Matches(@"state\.marked\s*=\s*true", move);
        Assert.Contains("report(state)", move, StringComparison.Ordinal);

        // Only when this move inked a segment: jitter at the press point must not mark it.
        Assert.Matches(@"inked\s*&&\s*!\s*state\.marked", move);
        Assert.Matches(@"next\.x\s*===\s*from\.x\s*&&\s*next\.y\s*===\s*from\.y", move);

        // One layout read per move, not one per coalesced sample.
        Assert.Matches(@"point\(\s*sample\s*,\s*box\s*\)", move);

        // Each coalesced point is its own segment, rather than one ever-growing path re-stroked.
        Assert.Contains("getCoalescedEvents", move, StringComparison.Ordinal);
        Assert.Contains("state.lastPoint", move, StringComparison.Ordinal);
        Assert.Contains("beginPath()", move, StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_photo_control_counts_what_has_been_chosen_against_what_is_allowed()
    {
        var html = await RenderCaptureAsync(Parcel);
        var text = SharedMarkup.TextOf(html);

        // Read from page text: the badge nests a span, so reading the element would stop early.
        Assert.Contains("dt-proof-photo-count", html, StringComparison.Ordinal);
        Assert.Contains("Обрано фотографій", text, StringComparison.Ordinal);
        Assert.Contains($"0 / {ProofAssetRules.MaximumPhotos}", text, StringComparison.Ordinal);

        Assert.Contains("dt-proof-photo-add", html, StringComparison.Ordinal);

        // The accept list mirrors ProofAssetRules; image/* would let HEIC through only to be refused.
        var picker = Regex.Match(
            html,
            @"<input[^>]*dt-proof-picker[^>]*>",
            RegexOptions.None,
            TimeSpan.FromSeconds(5));

        Assert.True(picker.Success, html);
        Assert.Contains("multiple", picker.Value, StringComparison.Ordinal);
        Assert.Contains("accept=\"image/png,image/jpeg,image/webp\"", picker.Value, StringComparison.Ordinal);

        // No capture attribute: on phones it opens the camera for a single frame, overriding multiple.
        Assert.DoesNotContain("capture=", picker.Value, StringComparison.Ordinal);

        Assert.Equal(1, SharedMarkup.Occurrences(html, "dt-proof-picker"));
        Assert.DoesNotContain("disabled", picker.Value, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(0, true)]
    [InlineData(4, true)]
    [InlineData(ProofAssetRules.MaximumPhotos, false)]
    [InlineData(ProofAssetRules.MaximumPhotos + 1, false)]
    public void The_add_tile_is_withdrawn_at_the_maximum_and_never_refuses_a_file(int chosen, bool offered)
    {
        // A drawing decision only: CaptureProofCommandValidator owns the limit.
        Assert.Equal(offered, Web.Components.Pages.Deliveries.Proof.ProofCapture.OffersAnotherPhoto(chosen));
    }

    [Theory]
    [InlineData(0, false)]
    [InlineData(ProofAssetRules.MaximumPhotos, false)]
    [InlineData(ProofAssetRules.MaximumPhotos + 1, true)]
    public void A_selection_over_the_ceiling_is_named_rather_than_counted(int chosen, bool over)
    {
        // Picking adds, so seven is reachable; the badge names the overflow rather than showing "7 / 5".
        Assert.Equal(over, Web.Components.Pages.Deliveries.Proof.ProofCapture.IsOverTheLimit(chosen));
    }

    [Fact]
    public async Task A_dropoff_with_no_resolved_address_still_names_where_the_parcel_is_going()
    {
        var unresolved = Parcel with
        {
            Dropoff = new LocationView(new MapLocation(50.4470, 30.5220), null),
        };

        var text = SharedMarkup.TextOf(await RenderCaptureAsync(unresolved));

        Assert.Contains("50.447; 30.522", text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_capture_with_nowhere_to_record_it_cannot_be_sent()
    {
        // This panel has no coordinate box, so submit stays disabled until the device reports a location.
        var html = await RenderCaptureAsync(Parcel);

        var submit = Regex.Match(
            html,
            @"<button[^>]*dt-proof-submit[^>]*>",
            RegexOptions.None,
            TimeSpan.FromSeconds(5));

        Assert.True(submit.Success, html);
        Assert.Contains("disabled", submit.Value, StringComparison.Ordinal);

        var label = SharedMarkup.TextOf(SharedMarkup.ElementWithClass(html, "button", "dt-proof-submit"));

        Assert.Contains("Зберегти підтвердження", label, StringComparison.Ordinal);
        Assert.DoesNotContain("Зберігаємо", label, StringComparison.Ordinal);

        Assert.Contains("Визначаємо місце", SharedMarkup.TextOf(html), StringComparison.Ordinal);
    }

    private static string HandlerBody(string module, string name)
    {
        var start = module.IndexOf($"const {name} = (event) => {{", StringComparison.Ordinal);

        Assert.True(start >= 0, $"The pad's module defines no {name} handler.");

        // Ends at the four-space-indented close, where a handler declared inside attach() ends.
        var end = module.IndexOf("\n    };", start, StringComparison.Ordinal);

        Assert.True(end > start, $"{name} is never closed.");

        return module[start..end];
    }

    private static string ClearBody(string module)
    {
        var start = module.IndexOf("export function clear", StringComparison.Ordinal);

        Assert.True(start >= 0, "The pad's module exports no clear().");

        // Ends at the first-column brace, where a top-level function ends.
        var end = module.IndexOf("\n}", start, StringComparison.Ordinal);

        Assert.True(end > start, "clear() is never closed.");

        return module[start..end];
    }

    private static readonly AssignedDeliverySummary Parcel = new(
        1,
        new LocationView(new MapLocation(50.4501, 30.5234), "вул. Січових Стрільців, 5"),
        new LocationView(new MapLocation(50.4470, 30.5220), "вул. Хрещатик, 22"),
        "Дві коробки",
        4.5m,
        null,
        Noon,
        Noon.AddHours(2),
        DeliveryStatus.InTransit,
        Noon.AddDays(-1),
        false);

    /// <summary>Static rendering never reaches OnAfterRenderAsync, so this is the "location pending" state.</summary>
    private static Task<string> RenderCaptureAsync(AssignedDeliverySummary? summary) =>
        ComponentRenderer.RenderAsync<Web.Components.Pages.Deliveries.Proof.ProofCapture>(
            new Dictionary<string, object?>(StringComparer.Ordinal)
            {
                ["DeliveryId"] = 1,
                ["Summary"] = summary,
            },
            services => services.AddSingleton<IProofOfDeliveryService>(new StubProofService(null)));

    private static Task<string> RenderProofAsync(string? capturedByName) =>
        ComponentRenderer.RenderAsync<Web.Components.Pages.Deliveries.Proof.ProofView>(
            new Dictionary<string, object?>(StringComparer.Ordinal)
            {
                ["DeliveryId"] = 1,
            },
            services => services.AddSingleton<IProofOfDeliveryService>(
                new StubProofService(capturedByName)));

    private sealed class StubProofService(string? capturedByName) : IProofOfDeliveryService
    {
        public Task<ProofOfDeliveryView> CaptureAsync(
            int deliveryId,
            CaptureProofCommand command,
            CancellationToken cancellationToken) =>
            Task.FromResult(View());

        public Task<ProofOfDeliveryView> GetAsync(int deliveryId, CancellationToken cancellationToken) =>
            Task.FromResult(View());

        public Task<ProofAssetContent> OpenAssetAsync(int assetId, CancellationToken cancellationToken) =>
            Task.FromResult(new ProofAssetContent("image/png", Stream.Null));

        private ProofOfDeliveryView View() =>
            new(
                1,
                "Олена Петренко",
                new LocationView(new MapLocation(50.4501, 30.5234), null),
                Noon,
                capturedByName,
                [
                    new ProofAssetView(7, ProofAssetKind.Signature, "image/png"),
                    new ProofAssetView(8, ProofAssetKind.Photo, "image/jpeg"),
                ]);
    }

    /// <summary>OpenReadStream returns a real stream so the two branches of the panel can be told apart.</summary>
    private sealed class StubBrowserFile(long size) : IBrowserFile
    {
        public string Name => "фото.jpg";

        public DateTimeOffset LastModified => Noon;

        public long Size => size;

        public string ContentType => "image/jpeg";

        public Stream OpenReadStream(
            long maxAllowedSize = 512000,
            CancellationToken cancellationToken = default) =>
            new MemoryStream([1, 2, 3], writable: false);
    }
}
