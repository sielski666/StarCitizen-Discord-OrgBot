using Discord;
using OrgBot.Abstractions.Settings;
using OrgBot.Modules.Portal;
using OrgBot.Overlay.Client;
using OrgBot.Overlay.Platform;
using OrgBot.Overlay.ViewModels;

namespace OrgBot.Tests;

public sealed class PortalTests
{
    private sealed class MemorySettings : IAddonSettings
    {
        public Dictionary<string, string> Values { get; } = [];

        public Task<string?> GetAsync(string addonId, string key, CancellationToken cancellationToken = default) =>
            Task.FromResult(Values.GetValueOrDefault($"{addonId}/{key}"));

        public Task SetAsync(string addonId, string key, string? value, CancellationToken cancellationToken = default)
        {
            if (value is null)
            {
                Values.Remove($"{addonId}/{key}");
            }
            else
            {
                Values[$"{addonId}/{key}"] = value;
            }

            return Task.CompletedTask;
        }
    }

    private static PortalAccess Access(MemorySettings settings, string name = "ArmorEx Members Portal", string url = "https://armorex.org/members/") =>
        new(settings, new FixedOptions<PortalOptions>(new PortalOptions { Name = name, Url = url }));

    [Theory]
    [InlineData("https://armorex.org/members/", "https://armorex.org/members/")]
    [InlineData("armorex.org/members", "https://armorex.org/members")]
    [InlineData("  https://armorex.org  ", "https://armorex.org/")]
    public void Accepts_https_addresses(string input, string expected)
    {
        Assert.True(PortalAccess.TryNormalize(input, out var url));
        Assert.Equal(expected, url);
    }

    [Theory]
    [InlineData("")]
    [InlineData("http://armorex.org/members/")] // logins must not travel unencrypted
    [InlineData("javascript:alert(1)")]
    [InlineData("https://localhost/")]
    [InlineData("https://user:pass@armorex.org/")]
    [InlineData("not a website")]
    public void Refuses_anything_else(string input) => Assert.False(PortalAccess.TryNormalize(input, out _));

    [Fact]
    public async Task Uses_appsettings_until_an_admin_picks_another_portal_then_resets()
    {
        var settings = new MemorySettings();
        var portal = Access(settings);
        Assert.Equal(new PortalLink("ArmorEx Members Portal", "https://armorex.org/members/"), await portal.GetAsync());

        await portal.SetAsync("Our wiki", "https://wiki.example.org/");
        Assert.Equal(new PortalLink("Our wiki", "https://wiki.example.org/"), await portal.GetAsync());

        await portal.ResetAsync();
        Assert.Equal("https://armorex.org/members/", (await portal.GetAsync()).Url);
    }

    [Fact]
    public async Task No_portal_when_nothing_is_set()
    {
        var link = await Access(new MemorySettings(), name: "", url: "").GetAsync();
        Assert.False(link.IsSet);
        Assert.Equal(PortalAccess.DefaultName, link.Name);
        Assert.Empty(PortalViews.Home(link).Components.Components);
    }

    [Fact]
    public void Names_are_trimmed_and_never_empty()
    {
        Assert.Equal(PortalAccess.DefaultName, PortalAccess.CleanName("   "));
        Assert.Equal(PortalAccess.MaxNameLength, PortalAccess.CleanName(new string('x', 100)).Length);
    }

    [Fact]
    public void Member_page_has_a_link_button_to_the_portal()
    {
        var page = PortalViews.Home(new PortalLink("ArmorEx Members Portal", "https://armorex.org/members/"));
        var button = Assert.IsType<ButtonComponent>(Assert.Single(page.Components.Components.SelectMany(r => ((ActionRowComponent)r).Components)));
        Assert.Equal(ButtonStyle.Link, button.Style);
        Assert.Equal("https://armorex.org/members/", button.Url);
        Assert.Contains("armorex.org", page.Embed.Description);
    }

    [Fact]
    public void Settings_page_has_change_and_reset_buttons()
    {
        var ids = PortalViews.Settings(new PortalLink("X", "https://armorex.org/"))
            .Components.Components.SelectMany(r => ((ActionRowComponent)r).Components).OfType<ButtonComponent>()
            .Select(b => b.CustomId).Where(id => id is not null).ToList();
        Assert.Equal(["portal:edit", "portal:reset"], ids);
    }

    // ---- overlay ----

    [Theory]
    [InlineData("https://armorex.org/members/", "https://armorex.org/members/")]
    [InlineData("armorex.org/members/", "https://armorex.org/members/")]
    [InlineData("http://armorex.org/members/", null)]
    [InlineData("", null)]
    [InlineData("file:///C:/Windows/", null)]
    public void Overlay_only_opens_https_portals(string url, string? expected) =>
        Assert.Equal(expected, OverlaySettings.PortalAddressOf(url)?.AbsoluteUri);

    [Fact]
    public void Overlay_defaults_to_the_armorex_portal_and_starts_there_without_the_bot()
    {
        var settings = new OverlaySettings();
        Assert.Equal("https://armorex.org/members/", settings.PortalAddress?.AbsoluteUri);

        var vm = new MainViewModel(settings, _ => { });
        Assert.True(vm.HasPortal);
        Assert.Equal(MainViewModel.PortalTab, vm.Tab);
        Assert.Equal("armorex.org", vm.PortalHost);

        var opened = 0;
        vm.PortalRequested += () => opened++;
        vm.OpenPortalCommand.Execute(null);
        Assert.Equal(1, opened);
    }

    [Fact]
    public void Portal_window_has_no_saved_size_until_it_is_first_closed()
    {
        var path = Path.Combine(Path.GetTempPath(), $"overlay-{Guid.NewGuid():N}.json");
        try
        {
            var fresh = new OverlaySettings();
            Assert.Null(fresh.PortalWidth); // opens at most of the screen the first time
            Assert.False(fresh.PortalMaximized);
            Assert.InRange(OverlaySettings.PortalScreenShare, 0.7, 0.95);

            fresh.PortalLeft = 100;
            fresh.PortalTop = 50;
            fresh.PortalWidth = 1600;
            fresh.PortalHeight = 900;
            fresh.PortalMaximized = true;
            fresh.Save(path);
            var loaded = OverlaySettings.Load(path);
            Assert.Equal((100d, 50d, 1600d, 900d, true),
                (loaded.PortalLeft!.Value, loaded.PortalTop!.Value, loaded.PortalWidth!.Value, loaded.PortalHeight!.Value, loaded.PortalMaximized));
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void Members_signed_in_to_the_bot_start_on_the_sign_in_tab_until_connected()
    {
        var vm = new MainViewModel(new OverlaySettings { SavedToken = "plain:dG9rZW4=" }, _ => { });
        Assert.Equal(MainViewModel.SignInTab, vm.Tab);
    }

    [Fact]
    public void Jobs_tab_is_switched_off_for_now_even_when_the_jobs_add_on_is_on()
    {
        var vm = new MainViewModel(new OverlaySettings(), _ => { }) { HasJobs = true };
        Assert.False(vm.ShowJobsTab);
        vm.SignedIn = true;
        Assert.False(vm.ShowMeTab); // the Me tab is off for now too
    }

    [Fact]
    public void No_portal_tab_when_the_address_is_cleared()
    {
        var vm = new MainViewModel(new OverlaySettings { PortalUrl = "" }, _ => { });
        Assert.False(vm.HasPortal);
        Assert.Equal(MainViewModel.SignInTab, vm.Tab);
        vm.OpenPortalCommand.Execute(null); // does nothing, doesn't throw
    }

    [Fact]
    public void Portal_theme_is_on_by_default_and_remembered()
    {
        Assert.True(new OverlaySettings().PortalTheme);
        Assert.False(new OverlaySettings().PortalSafeRendering); // the graphics card is used unless a member switches it off
        var path = Path.Combine(Path.GetTempPath(), $"overlay-{Guid.NewGuid():N}.json");
        try
        {
            new OverlaySettings { PortalTheme = false, PortalSafeRendering = true }.Save(path);
            var loaded = OverlaySettings.Load(path);
            Assert.False(loaded.PortalTheme);
            Assert.True(loaded.PortalSafeRendering);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void Portal_theme_stylesheet_is_built_into_the_overlay()
    {
        Assert.Contains("--ob-accent", PortalThemeScript.Stylesheet);
        Assert.Contains("#5ccad6", PortalThemeScript.Stylesheet);
        Assert.Contains("--primary-color: #4fc3d1", PortalThemeScript.Stylesheet); // the portal app's own colours
    }

    [Fact]
    public void Portal_theme_only_applies_to_the_portal_site()
    {
        var script = PortalThemeScript.Apply("www.ArmorEx.org");
        Assert.Contains("!== site) return;", script);
        Assert.Contains("})(\"armorex.org\", ", script);
        Assert.Contains("window.__orgbotTheme", script); // the recolouring pass is included
        Assert.Contains(PortalThemeScript.StyleId, script);
        Assert.Contains(PortalThemeScript.StyleId, PortalThemeScript.Remove);
        Assert.Contains("__orgbotTheme.off()", PortalThemeScript.Remove);
    }

    [Theory]
    [InlineData("armorex.org", "armorex.org")]
    [InlineData("WWW.armorex.org", "armorex.org")]
    [InlineData("members.armorex.org", "members.armorex.org")]
    public void Portal_theme_matches_the_site_with_or_without_www(string host, string expected) =>
        Assert.Equal(expected, PortalThemeScript.BareHost(host));

    [Fact]
    public void WebView2_loader_is_carried_in_the_overlay_and_unpacked_once()
    {
        var folder = Path.Combine(Path.GetTempPath(), $"loader-{Guid.NewGuid():N}");
        try
        {
            var first = WebView2Loader.Unpack(folder);
            var dll = Path.Combine(first, WebView2Loader.FileName);
            Assert.True(File.Exists(dll));
            Assert.True(new FileInfo(dll).Length > 50_000);
            Assert.Equal((byte)'M', File.ReadAllBytes(dll)[0]); // a Windows DLL ("MZ")
            var written = File.GetLastWriteTimeUtc(dll);

            Assert.Equal(first, WebView2Loader.Unpack(folder)); // the same folder, not written again
            Assert.Equal(written, File.GetLastWriteTimeUtc(dll));
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }
}
