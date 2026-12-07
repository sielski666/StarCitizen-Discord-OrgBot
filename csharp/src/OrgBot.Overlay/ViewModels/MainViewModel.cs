using System.Collections.ObjectModel;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using OrgBot.Overlay.Client;
using OrgBot.Overlay.Platform;

namespace OrgBot.Overlay.ViewModels;

/// <summary>
/// The whole overlay: the org bot's tabs (Comms, Voice, Jobs, Me) once signed in, the sign-in tab before that, the
/// Portal tab (works without the bot), and pop-ups.
/// </summary>
public sealed partial class MainViewModel : ObservableObject
{
    public const int CommsTab = 0, VoiceTab = 1, JobsTab = 2, AccountTab = 3, SignInTab = 4, PortalTab = 5;

    private readonly OverlaySettings _settings;
    private readonly Action<OverlaySettings> _save;
    private readonly Func<HttpClient> _httpFactory;
    private readonly Func<Uri, CancellationToken, Task<System.Net.WebSockets.WebSocket>> _connect;
    private OrgApi? _api;
    private CancellationTokenSource? _session;
    private bool _refreshQueued;

    public MainViewModel(OverlaySettings settings, Action<OverlaySettings>? save = null, Func<HttpClient>? httpFactory = null,
        Func<Uri, CancellationToken, Task<System.Net.WebSockets.WebSocket>>? connect = null)
    {
        _settings = settings;
        _save = save ?? (s => s.Save());
        _httpFactory = httpFactory ?? (() => new HttpClient { Timeout = TimeSpan.FromSeconds(20) });
        _connect = connect ?? LiveFeed.ConnectAsync;
        _serverUrl = settings.ServerUrl;
        State.LoudChannels.UnionWith(settings.LoudChannels);
        // Signed-in members land on their channels once connected; everyone else starts on the portal.
        _tab = HasPortal && settings.SavedToken is null ? PortalTab : SignInTab;
    }

    // ---- members portal (works without the bot) ------------------------------------------------------------------

    public bool HasPortal => _settings.PortalAddress is not null;

    public string PortalName => _settings.PortalName;

    public string PortalHost => _settings.PortalAddress?.Host ?? "";

    /// <summary>The window opens the portal window when this fires.</summary>
    public event Action? PortalRequested;

    [RelayCommand]
    private void OpenPortal()
    {
        if (HasPortal)
        {
            PortalRequested?.Invoke();
        }
    }

    [RelayCommand]
    private void OpenPortalInBrowser()
    {
        if (_settings.PortalAddress is { } address)
        {
            LoopbackLogin.OpenInBrowser(address);
        }
    }

    public OverlayState State { get; } = new();

    public ObservableCollection<ChannelItem> Channels { get; } = [];

    public ObservableCollection<MessageItem> Messages { get; } = [];

    public ObservableCollection<VoiceChannelItem> Voice { get; } = [];

    public ObservableCollection<JobItem> Jobs { get; } = [];

    public ObservableCollection<SummaryLine> AccountLines { get; } = [];

    public ObservableCollection<ToastItem> Toasts { get; } = [];

    // ---- sign-in -------------------------------------------------------------------------------------------------

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SignInCommand))]
    private string _serverUrl;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowLogin), nameof(ShowMeTab))]
    private bool _signedIn;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SignInCommand))]
    private bool _working;

    [ObservableProperty]
    private string? _loginMessage;

    public bool ShowLogin => !SignedIn;

    [ObservableProperty]
    private string _who = "";

    // ---- status bar ----------------------------------------------------------------------------------------------

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsLive))]
    private string _status = "OFFLINE";

    public bool IsLive => Status == "LIVE";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ModeText))]
    private bool _clickThrough;

    public string ModeText => (ClickThrough ? "Click-through" : "Interactive") + $" · {KeyName(_settings.ToggleKey)}  ·  Hide {KeyName(_settings.HideKey)}";

    // ---- tabs ----------------------------------------------------------------------------------------------------

    [ObservableProperty]
    private int _tab;

    [ObservableProperty]
    private bool _hasComms;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowJobsTab))]
    private bool _hasJobs;

    /// <summary>The Jobs tab is switched off in the overlay for now. Set to true to bring it back.</summary>
    public static readonly bool JobsTabEnabled = false;

    public bool ShowJobsTab => JobsTabEnabled && HasJobs;

    /// <summary>The Me tab (credits, rank, treasury...) is switched off in the overlay for now. True brings it back.</summary>
    public static readonly bool MeTabEnabled = false;

    public bool ShowMeTab => MeTabEnabled && SignedIn;

    /// <summary>Where to land after signing in: the first tab that's switched on.</summary>
    private int FirstTab => HasComms ? CommsTab : ShowJobsTab ? JobsTab : ShowMeTab ? AccountTab : HasPortal ? PortalTab : CommsTab;

    [ObservableProperty]
    private bool _hasAccount;

    [ObservableProperty]
    private string _unreadBadge = "";

    [ObservableProperty]
    private string _jobsBadge = "";

    [ObservableProperty]
    private bool _noJobs = true;

    // ---- comms ---------------------------------------------------------------------------------------------------

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanType), nameof(DraftHint), nameof(Topic), nameof(IsLoud))]
    [NotifyCanExecuteChangedFor(nameof(SendCommand), nameof(LoadOlderCommand))]
    private ChannelItem? _selectedChannel;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SendCommand))]
    private string _draft = "";

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SendCommand))]
    private bool _sending;

    [ObservableProperty]
    private string? _commsError;

    public bool CanType => SelectedChannel?.Channel.CanSend == true;

    public string DraftHint => SelectedChannel is null ? "Pick a channel" :
        CanType ? $"Message #{SelectedChannel.Channel.Name}" : "You can't post in this channel";

    public string? Topic => SelectedChannel?.Channel.Topic;

    public bool IsLoud
    {
        get => SelectedChannel is { } c && State.LoudChannels.Contains(c.Id);
        set
        {
            if (SelectedChannel is not { } c)
            {
                return;
            }

            if (value)
            {
                State.LoudChannels.Add(c.Id);
            }
            else
            {
                State.LoudChannels.Remove(c.Id);
            }

            _settings.LoudChannels = State.LoudChannels.ToList();
            _save(_settings);
            OnPropertyChanged();
        }
    }

    // ---- account -------------------------------------------------------------------------------------------------

    [ObservableProperty]
    private string _level = "";

    [ObservableProperty]
    private double _levelProgress;

    [ObservableProperty]
    private string _levelHint = "";

    [ObservableProperty]
    private bool _hasLevel;

    /// <summary>Called by the window once it's on screen.</summary>
    public async Task StartAsync()
    {
        if (_settings.Server is not null && _settings.Token is { } token)
        {
            await ConnectAsync(_settings.Server, token);
        }
    }

    private bool CanSignIn() => !Working && OverlaySettings.Normalize(ServerUrl).Length > 0;

    [RelayCommand(CanExecute = nameof(CanSignIn))]
    private async Task SignInAsync()
    {
        _settings.ServerUrl = OverlaySettings.Normalize(ServerUrl);
        ServerUrl = _settings.ServerUrl;
        if (_settings.Server is not { } server)
        {
            LoginMessage = "That doesn't look like a web address. Ask your org's admin for the bot's address.";
            return;
        }

        Working = true;
        try
        {
            using var login = new LoopbackLogin(server);
            LoginMessage = "Your browser opened: sign in with Discord there, then come back.";
            LoopbackLogin.OpenInBrowser(login.LoginUrl);
            var token = await login.WaitForTokenAsync(TimeSpan.FromMinutes(5));
            _settings.Token = token;
            _save(_settings);
            await ConnectAsync(server, token);
        }
        catch (Exception e)
        {
            LoginMessage = e is TimeoutException ? e.Message : $"Sign-in didn't work: {e.Message}";
        }
        finally
        {
            Working = false;
        }
    }

    [RelayCommand]
    private void SignOut()
    {
        _settings.Token = null;
        _save(_settings);
        Disconnect("Signed out.");
    }

    public async Task ConnectAsync(Uri server, string token)
    {
        Disconnect(null);
        var session = _session = new CancellationTokenSource();
        var http = _httpFactory();
        http.BaseAddress ??= server;
        _api = new OrgApi(http);
        _api.SignIn(token);
        Working = true;
        LoginMessage = "Connecting…";
        try
        {
            State.Me = await _api.GetMeAsync(session.Token) ?? throw new SignedOutException();
            Who = State.Me.Name ?? "member";
            SignedIn = true;
            LoginMessage = null;
            await ReloadAsync(session.Token);
            if (Tab == SignInTab)
            {
                Tab = FirstTab;
            }

            var feed = new LiveFeed(_connect);
            feed.FrameReceived += frame => Dispatcher.UIThread.Post(() => OnFrame(frame));
            feed.StateChanged += state => Dispatcher.UIThread.Post(() => OnFeedState(state));
            _ = feed.RunAsync(server, token, session.Token);
        }
        catch (SignedOutException)
        {
            _settings.Token = null;
            _save(_settings);
            Disconnect("Your sign-in has expired. Sign in again.");
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException)
        {
            Disconnect($"Can't reach the bot at {server.Host}. Is it running? ({e.Message})");
        }
        finally
        {
            Working = false;
        }
    }

    public void Shutdown() => _session?.Cancel();

    private void Disconnect(string? message)
    {
        _session?.Cancel();
        _session = null;
        _api?.Http.Dispose();
        _api = null;
        SignedIn = false;
        HasComms = false;
        HasJobs = false;
        HasAccount = false;
        if (Tab != PortalTab)
        {
            Tab = SignInTab;
        }

        Status = "OFFLINE";
        LoginMessage = message;
        Channels.Clear();
        Messages.Clear();
        Voice.Clear();
        Jobs.Clear();
        AccountLines.Clear();
    }

    /// <summary>Fetches everything again (after sign-in, and when features are switched on or off).</summary>
    private async Task ReloadAsync(CancellationToken ct)
    {
        var api = _api!;
        State.Addons = await api.GetAddonsAsync(ct);
        HasComms = State.IsOn("overlay");
        HasJobs = State.IsOn("jobs");
        HasAccount = State.IsOn("accounts") || State.IsOn("treasury") || State.IsOn("bonds") || State.IsOn("stocks");

        if (HasComms)
        {
            State.SetChannels(await api.GetChannelsAsync(ct));
            State.SetVoice(await api.GetVoiceAsync(ct));
        }
        else
        {
            State.SetChannels([]);
            State.SetVoice([]);
        }

        State.SetJobs(ShowJobsTab ? await api.GetOpenJobsAsync(ct) : []);
        await RefreshMemberAsync(ct);

        var previous = SelectedChannel?.Id ?? _settings.LastChannelId;
        Channels.ReplaceWith(State.Channels.Select(c => new ChannelItem(c) { Unread = State.UnreadIn(c.Id) }));
        SelectedChannel = Channels.FirstOrDefault(c => c.Id == previous) ?? Channels.FirstOrDefault();
        UpdateVoice();
        UpdateJobs();
        if (!HasComms && Tab is CommsTab or VoiceTab)
        {
            Tab = FirstTab;
        }
    }

    /// <summary>The member's own numbers: credits, level, treasury, IOUs, stocks.</summary>
    private async Task RefreshMemberAsync(CancellationToken ct)
    {
        if (!MeTabEnabled)
        {
            return; // nothing on screen uses these numbers while the Me tab is off
        }

        var api = _api!;
        State.Account = State.IsOn("accounts") ? await api.GetAccountAsync(ct) : null;
        State.Treasury = State.IsOn("treasury") ? await api.GetTreasuryAsync(ct) : null;
        State.Bonds = State.IsOn("bonds") ? await api.GetBondsAsync(ct) : [];
        State.Market = State.IsOn("stocks") ? await api.GetMarketAsync(ct) : null;
        State.Holding = State.IsOn("stocks") ? await api.GetHoldingAsync(ct) : null;
        UpdateAccount();
    }

    private void OnFeedState(FeedState state)
    {
        Status = state switch
        {
            FeedState.Live => "LIVE",
            FeedState.Connecting => "CONNECTING…",
            FeedState.Reconnecting => "RECONNECTING…",
            _ => "OFFLINE",
        };

        if (state == FeedState.SignedOut)
        {
            _settings.Token = null;
            _save(_settings);
            Disconnect("Your sign-in has expired. Sign in again.");
        }
        else if (state == FeedState.Live && _session is { } session)
        {
            // Anything could have happened while the connection was down.
            _ = SafeAsync(() => ReloadAsync(session.Token));
        }
    }

    public void OnFrame(Frame frame)
    {
        var result = State.Apply(frame);
        if (result.Changed.HasFlag(Changed.Messages) && frame.Data.TryGetProperty("channelId", out var channel) &&
            channel.GetString() == SelectedChannel?.Id)
        {
            ShowMessages();
        }

        if (result.Changed.HasFlag(Changed.Unread))
        {
            UpdateUnread();
        }

        if (result.Changed.HasFlag(Changed.Voice))
        {
            UpdateVoice();
        }

        if (result.Changed.HasFlag(Changed.Jobs))
        {
            UpdateJobs();
        }

        if ((result.Changed & (Changed.Treasury | Changed.Account | Changed.Market)) != 0)
        {
            UpdateAccount();
        }

        if (result.Changed.HasFlag(Changed.NeedsRefresh))
        {
            QueueRefresh(frame);
        }

        if (result.Changed.HasFlag(Changed.ChannelList))
        {
            QueueChannelReload();
        }

        if (result.Toast is { } toast)
        {
            ShowToast(toast);
        }
    }

    private void QueueRefresh(Frame frame)
    {
        if (_refreshQueued || _session is not { } session)
        {
            return;
        }

        _refreshQueued = true;
        var addonChange = frame.Data.TryGetProperty("type", out var t) && t.GetString() is "addon.enabled" or "addon.disabled";
        _ = SafeAsync(async () =>
        {
            await Task.Delay(500, session.Token); // several events often arrive together
            _refreshQueued = false;
            await (addonChange ? ReloadAsync(session.Token) : RefreshMemberAsync(session.Token));
        });
    }

    private bool _channelReloadQueued;

    private void QueueChannelReload()
    {
        if (_channelReloadQueued || _session is not { } session || _api is not { } api)
        {
            return;
        }

        _channelReloadQueued = true;
        _ = SafeAsync(async () =>
        {
            try
            {
                await Task.Delay(300, session.Token);
                await ReloadChannelsAsync(api, session.Token);
            }
            finally
            {
                _channelReloadQueued = false;
            }
        });
    }

    /// <summary>Fetches the channel and voice lists again and redraws them, keeping the open channel and unread counts.</summary>
    private async Task ReloadChannelsAsync(OrgApi api, CancellationToken ct)
    {
        if (!HasComms)
        {
            return;
        }

        State.SetChannels(await api.GetChannelsAsync(ct));
        State.SetVoice(await api.GetVoiceAsync(ct));
        var keep = SelectedChannel?.Id;
        var items = State.Channels.Select(c => new ChannelItem(c) { Unread = State.UnreadIn(c.Id) }).ToList();
        Channels.ReplaceWith(items);
        SelectedChannel = items.FirstOrDefault(c => c.Id == keep) ?? items.FirstOrDefault();
        if (keep is not null && SelectedChannel?.Id != keep)
        {
            CommsError = "That channel was deleted or you can no longer see it.";
        }

        UpdateUnread();
        UpdateVoice();
    }

    partial void OnSelectedChannelChanged(ChannelItem? value)
    {
        CommsError = null;
        State.Select(value?.Id);
        if (value is null)
        {
            Messages.Clear();
            return;
        }

        value.Unread = 0;
        UpdateUnread();
        _settings.LastChannelId = value.Id;
        _save(_settings);
        ShowMessages();
        if (!State.HasHistory(value.Id) && _api is { } api && _session is { } session)
        {
            _ = SafeAsync(async () =>
            {
                State.AddHistory(value.Id, await api.GetMessagesAsync(value.Id, ct: session.Token));
                if (SelectedChannel == value)
                {
                    ShowMessages();
                }
            });
        }
    }

    private bool CanSend() => CanType && !Sending && Draft.Trim().Length > 0;

    [RelayCommand(CanExecute = nameof(CanSend))]
    private async Task SendAsync()
    {
        if (_api is not { } api || SelectedChannel is not { } channel)
        {
            return;
        }

        Sending = true;
        CommsError = null;
        try
        {
            var result = await api.SendMessageAsync(channel.Id, Draft.Trim());
            if (result.Succeeded)
            {
                Draft = "";
            }
            else
            {
                CommsError = result.Error;
            }
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException)
        {
            CommsError = "Couldn't send: the bot isn't answering.";
        }
        finally
        {
            Sending = false;
        }
    }

    private bool CanLoadOlder() => SelectedChannel is not null;

    [RelayCommand(CanExecute = nameof(CanLoadOlder))]
    private async Task LoadOlderAsync()
    {
        if (_api is not { } api || SelectedChannel is not { } channel)
        {
            return;
        }

        var oldest = State.MessagesIn(channel.Id).FirstOrDefault()?.Id;
        await SafeAsync(async () =>
        {
            State.AddHistory(channel.Id, await api.GetMessagesAsync(channel.Id, oldest));
            ShowMessages();
        });
    }

    [RelayCommand]
    private void OpenToast(ToastItem toast)
    {
        Toasts.Remove(toast);
        if (toast.Toast.ChannelId is { } id && Channels.FirstOrDefault(c => c.Id == id) is { } channel)
        {
            Tab = CommsTab;
            SelectedChannel = channel;
        }
    }

    [RelayCommand]
    private Task RefreshAsync() => _session is { } session ? SafeAsync(() => ReloadAsync(session.Token)) : Task.CompletedTask;

    private void ShowMessages()
    {
        if (SelectedChannel is not { } channel)
        {
            return;
        }

        var items = new List<MessageItem>();
        Message? previous = null;
        foreach (var message in State.MessagesIn(channel.Id))
        {
            var continues = previous is not null && previous.AuthorId == message.AuthorId &&
                            message.Timestamp - previous.Timestamp < TimeSpan.FromMinutes(5);
            items.Add(new MessageItem(message, State.Mentions(message), continues));
            previous = message;
        }

        Messages.ReplaceWith(items);
        MessagesChanged?.Invoke();
    }

    /// <summary>Raised after the message list is redrawn (the window scrolls to the bottom).</summary>
    public event Action? MessagesChanged;

    private void UpdateUnread()
    {
        foreach (var channel in Channels)
        {
            channel.Unread = State.UnreadIn(channel.Id);
        }

        UnreadBadge = State.TotalUnread switch { 0 => "", > 99 => "99+", var n => n.ToString() };
    }

    private void UpdateVoice() =>
        Voice.ReplaceWith(State.Voice.Select(v => new VoiceChannelItem(v, State.Me?.Id)).OrderBy(v => v.IsEmpty));

    private void UpdateJobs()
    {
        var level = State.Account?.Level;
        Jobs.ReplaceWith(State.OpenJobs.Select(j => new JobItem(j, State.Me?.Id, level, JoinAsync, LeaveAsync)));
        JobsBadge = Jobs.Count == 0 ? "" : Jobs.Count.ToString();
        NoJobs = Jobs.Count == 0;
    }

    private Task JoinAsync(JobItem job) => JobActionAsync(job, (api, id) => api.JoinJobAsync(id));

    private Task LeaveAsync(JobItem job) => JobActionAsync(job, (api, id) => api.LeaveJobAsync(id));

    private async Task JobActionAsync(JobItem job, Func<OrgApi, string, Task<ApiResult>> action)
    {
        if (_api is not { } api)
        {
            return;
        }

        job.Busy = true;
        job.Error = null;
        try
        {
            var result = await action(api, job.Id);
            if (!result.Succeeded)
            {
                job.Error = result.Error;
            }

            // On success the live feed sends the updated job, which redraws the list.
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException)
        {
            job.Error = "The bot isn't answering. Try again in a moment.";
        }
        finally
        {
            job.Busy = false;
        }
    }

    private void UpdateAccount()
    {
        var lines = new List<SummaryLine>();
        if (State.Account is { } account)
        {
            lines.Add(new("ORG CREDITS", $"{account.Credits:N0}", "From jobs and IOUs"));
            lines.Add(new("REPUTATION", $"{account.Reputation:N0}", "Earned by finishing jobs"));
            Level = $"Level {account.Level} · {account.Tier}";
            // Reputation needed per level = (reputation + still needed) / (level + 1).
            var span = Math.Max(1, (account.Reputation + account.ReputationToNextLevel) / Math.Max(1, account.Level + 1));
            LevelProgress = Math.Clamp(1.0 - account.ReputationToNextLevel / (double)span, 0, 1);
            LevelHint = $"{account.ReputationToNextLevel:N0} reputation to level {account.Level + 1}";
            HasLevel = true;
        }
        else
        {
            HasLevel = false;
        }

        if (State.Bonds.Count > 0)
        {
            lines.Add(new("IOUS OWED", $"{State.Bonds.Sum(b => b.Amount):N0}", $"{State.Bonds.Count} IOU(s) · cash in via Discord"));
        }

        if (State.Holding is { Shares: > 0 } holding && State.Market is { } market)
        {
            lines.Add(new("STOCKS", $"{holding.Shares:N0}", $"Worth ~{holding.Shares * market.Price:N0} aUEC" +
                                                             (holding.Locked > 0 ? $" · {holding.Locked:N0} cashing out" : "")));
        }

        if (State.Market is { } m)
        {
            lines.Add(new("STOCK PRICE", $"{m.Price:N0}", $"{(m.ChangeTodayBps >= 0 ? "▲" : "▼")} {Math.Abs(m.ChangeTodayBps) / 100.0:0.00}% today"));
        }

        if (State.Treasury is { } treasury)
        {
            lines.Add(new("ORG TREASURY", $"{treasury.Balance:N0}", "aUEC"));
        }

        AccountLines.ReplaceWith(lines);
    }

    private void ShowToast(Toast toast)
    {
        var item = new ToastItem(toast);
        Toasts.Insert(0, item);
        while (Toasts.Count > 4)
        {
            Toasts.RemoveAt(Toasts.Count - 1);
        }

        if (toast.Important && _settings.Sounds)
        {
            WindowsOverlay.Ding();
        }

        DispatcherTimer.RunOnce(() => Toasts.Remove(item), TimeSpan.FromSeconds(toast.Important ? 12 : 7));
    }

    private async Task SafeAsync(Func<Task> work)
    {
        try
        {
            await work();
        }
        catch (OperationCanceledException)
        {
        }
        catch (SignedOutException)
        {
            _settings.Token = null;
            _save(_settings);
            Disconnect("Your sign-in has expired. Sign in again.");
        }
        catch (HttpRequestException)
        {
            Status = "RECONNECTING…"; // the feed reconnects and reloads by itself
        }
    }

    private static string KeyName(int vk) => vk is >= 0x70 and <= 0x87 ? $"F{vk - 0x6F}" : $"KEY {vk}";
}
