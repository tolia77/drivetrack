using System.Text.RegularExpressions;
using DriveTrack.Integration.Tests.Support;
using DriveTrack.Web.Components.Shared.DesignSystem;
using Microsoft.AspNetCore.Components;

namespace DriveTrack.Integration.Tests.Components;

// Escape and backdrop behaviour is asserted against the JS module source, since no harness here can
// press a key. Focus trapping comes from the native showModal(), so only that call is checked.
public class DialogTests
{
    [Fact]
    public async Task The_dialog_is_a_modal_dialog_labelled_by_its_own_title()
    {
        var html = await ComponentRenderer.RenderAsync<DtDialog>(new Dictionary<string, object?>
        {
            ["Title"] = "Підтвердження дії",
            ["ChildContent"] = (RenderFragment)(builder => builder.AddContent(0, "Тіло діалогу")),
        });

        Assert.Contains("<dialog", html, StringComparison.Ordinal);
        Assert.Contains(@"role=""dialog""", html, StringComparison.Ordinal);
        Assert.Contains(@"aria-modal=""true""", html, StringComparison.Ordinal);
        Assert.Contains("Тіло діалогу", html, StringComparison.Ordinal);

        var labelledBy = Regex.Match(
            html,
            @"aria-labelledby=""(?<id>[^""]+)""",
            RegexOptions.None,
            TimeSpan.FromSeconds(5));

        Assert.True(labelledBy.Success, $"The dialog carries no aria-labelledby:{Environment.NewLine}{html}");

        var id = labelledBy.Groups["id"].Value;
        var title = Regex.Match(
            html,
            $@"<h2[^>]*\bid=""{Regex.Escape(id)}""[^>]*>(?<text>.*?)</h2>",
            RegexOptions.Singleline,
            TimeSpan.FromSeconds(5));

        Assert.True(
            title.Success,
            $"aria-labelledby names '{id}', but no heading carries that id:{Environment.NewLine}{html}");

        Assert.Equal("Підтвердження дії", SharedMarkup.TextOf(title.Groups["text"].Value));
    }

    [Fact]
    public async Task The_dialog_is_never_rendered_already_open()
    {
        // A dialog with the open attribute is non-modal (no focus trap, backdrop or Escape) yet looks right.
        var html = await ComponentRenderer.RenderAsync<DtDialog>(new Dictionary<string, object?>
        {
            ["Title"] = "Заголовок",
        });

        var dialogTag = Regex.Match(html, "<dialog[^>]*>", RegexOptions.None, TimeSpan.FromSeconds(5));

        Assert.True(dialogTag.Success);
        Assert.DoesNotContain("open", dialogTag.Value, StringComparison.Ordinal);

        var module = SharedMarkup.ReadShared("DtDialog.razor.js");

        Assert.Contains("element.showModal();", module, StringComparison.Ordinal);
    }

    [Fact]
    public void The_module_reports_every_dismissal_to_dotnet()
    {
        var module = SharedMarkup.ReadShared("DtDialog.razor.js");

        Assert.Contains(@"addEventListener(""close""", module, StringComparison.Ordinal);
        Assert.Contains(@"invokeMethodAsync(""NotifyClosedAsync"")", module, StringComparison.Ordinal);

        Assert.Contains(
            "public Task NotifyClosedAsync()",
            SharedMarkup.ReadShared("DtDialog.razor"),
            StringComparison.Ordinal);
    }

    [Fact]
    public void A_click_closes_the_dialog_only_when_it_lands_on_the_backdrop()
    {
        // A backdrop click targets the dialog itself, so the identity check is the guard.
        var module = SharedMarkup.ReadShared("DtDialog.razor.js");

        const string Guard = "backdropPress && event.target === element";
        const string Close = "element.close();";

        var guard = module.IndexOf(Guard, StringComparison.Ordinal);

        Assert.True(guard >= 0, "The click listener does not compare the event target to the dialog.");

        var close = module.IndexOf(Close, guard, StringComparison.Ordinal);

        Assert.True(close > guard, "Nothing closes the dialog after the backdrop guard.");

        var between = module[(guard + Guard.Length)..close];

        Assert.DoesNotContain(";", between, StringComparison.Ordinal);
    }

    [Fact]
    public void A_press_closes_the_dialog_only_when_it_began_and_ended_on_the_backdrop()
    {
        // A drag across the panel edge clicks the dialog itself, so the click checks where the press
        // started and ended. Read as source: there is no JavaScript runner in this solution.
        var module = SharedMarkup.ReadShared("DtDialog.razor.js");

        Assert.Matches(@"addEventListener\(\s*""pointerdown""", module);
        Assert.Matches(@"addEventListener\(\s*""pointerup""", module);
        Assert.Matches(
            @"pressedOnBackdrop\s*=\s*event\.target\s*===\s*element",
            HandlerBody(module, "onPointerDown"));
        Assert.Matches(
            @"releasedOnBackdrop\s*=\s*event\.target\s*===\s*element",
            HandlerBody(module, "onPointerUp"));

        // Checked inside the click handler: both flags must reset on every click.
        var click = HandlerBody(module, "onClick");

        Assert.Matches(@"backdropPress\s*=\s*pressedOnBackdrop\s*&&\s*releasedOnBackdrop", click);
        Assert.Matches(@"pressedOnBackdrop\s*=\s*false", click);
        Assert.Matches(@"releasedOnBackdrop\s*=\s*false", click);
    }

    [Fact]
    public async Task The_confirmation_offers_a_destructive_confirm_and_a_distinct_cancel()
    {
        var html = await RenderConfirmationAsync();

        Assert.Contains("<dialog", html, StringComparison.Ordinal);
        Assert.Contains("Цю дію не можна скасувати.", html, StringComparison.Ordinal);

        var confirm = SharedMarkup.ElementWithClass(html, "button", "dt-confirm-accept");
        var cancel = SharedMarkup.ElementWithClass(html, "button", "dt-confirm-cancel");

        Assert.Contains("btn-danger", html, StringComparison.Ordinal);

        Assert.Contains("<svg", confirm, StringComparison.Ordinal);

        var confirmText = SharedMarkup.TextOf(confirm);
        var cancelText = SharedMarkup.TextOf(cancel);

        Assert.True(SharedMarkup.IsUkrainian(confirmText), $"Confirm reads '{confirmText}'.");
        Assert.False(SharedMarkup.HasLatinWord(confirmText), $"Confirm reads '{confirmText}'.");
        Assert.True(SharedMarkup.IsUkrainian(cancelText), $"Cancel reads '{cancelText}'.");
        Assert.False(SharedMarkup.HasLatinWord(cancelText), $"Cancel reads '{cancelText}'.");

        Assert.NotEqual(confirmText, cancelText, StringComparer.Ordinal);
    }

    [Theory]
    [InlineData("dt-confirm-accept", "ConfirmAsync")]
    [InlineData("dt-confirm-cancel", "CancelAsync")]
    public void Each_action_is_bound_to_the_handler_that_matches_its_label(string className, string handler)
    {
        // Checked on the markup: swapped bindings would pass every method-body assertion.
        var source = SharedMarkup.ReadShared("DtConfirmDialog.razor");

        var button = Regex.Match(
            source,
            $"<button[^>]*{Regex.Escape(className)}[^>]*>",
            RegexOptions.None,
            TimeSpan.FromSeconds(5));

        Assert.True(button.Success, $"DtConfirmDialog has no button carrying '{className}'.");
        Assert.Contains($"@onclick=\"{handler}\"", button.Value, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_confirmation_offers_one_way_to_decline_rather_than_two()
    {
        var confirmation = await RenderConfirmationAsync();

        Assert.DoesNotContain("dt-dialog-close", confirmation, StringComparison.Ordinal);

        var plain = await ComponentRenderer.RenderAsync<DtDialog>(new Dictionary<string, object?>
        {
            ["Title"] = "Заголовок",
        });

        Assert.DoesNotContain("dt-dialog-close", plain, StringComparison.Ordinal);
        Assert.DoesNotContain("dt-dialog-actions", plain, StringComparison.Ordinal);
        Assert.Contains("dt-dialog-dismiss", plain, StringComparison.Ordinal);
        Assert.Contains("dt-dialog-dismiss", confirmation, StringComparison.Ordinal);
    }

    [Fact]
    public void Cancelling_never_reaches_the_confirm_callback()
    {
        var source = SharedMarkup.ReadShared("DtConfirmDialog.razor");

        Assert.Equal(1, SharedMarkup.Occurrences(source, "OnConfirmed.InvokeAsync()"));

        var confirmMethod = source.IndexOf("private async Task ConfirmAsync()", StringComparison.Ordinal);
        var invocation = source.IndexOf("OnConfirmed.InvokeAsync()", StringComparison.Ordinal);

        Assert.True(confirmMethod >= 0, "DtConfirmDialog has no ConfirmAsync.");
        Assert.True(invocation > confirmMethod, "The confirm callback is raised outside ConfirmAsync.");

        Assert.Contains("private Task CancelAsync() => CloseAsync();", source, StringComparison.Ordinal);

        Assert.Contains("if (_confirmed)", source, StringComparison.Ordinal);
        Assert.Contains("_confirmed = false;", source, StringComparison.Ordinal);
    }

    // The body of handler name inside open(), up to the eight-space-indented close that ends it.
    private static string HandlerBody(string module, string name)
    {
        var start = module.IndexOf($"const {name} = (event) => {{", StringComparison.Ordinal);

        Assert.True(start >= 0, $"The dialog's module defines no {name} handler.");

        var end = module.IndexOf("\n        };", start, StringComparison.Ordinal);

        Assert.True(end > start, $"{name} is never closed.");

        return module[start..end];
    }

    private static Task<string> RenderConfirmationAsync() =>
        ComponentRenderer.RenderAsync<DtConfirmDialog>(new Dictionary<string, object?>
        {
            ["Title"] = "Видалити запис?",
            ["Message"] = "Цю дію не можна скасувати.",
        });
}
