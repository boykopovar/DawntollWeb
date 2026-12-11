using Dawntoll.Core.Multiplayer;
using Dawntoll.Core.Networking;
using Dawntoll.Web.Browser;
using Dawntoll.Web.Signaling;
using Microsoft.AspNetCore.Components;
using Microsoft.JSInterop;

namespace Dawntoll.Web;

public partial class App
{
    [Inject] private CrewLobby Session { get; set; } = null!;
    [Inject] private BrowserBridge Browser { get; set; } = null!;
    [Inject] private NavigationManager Navigation { get; set; } = null!;
    private IJSObjectReference? _locationWatcher;
    private IJSObjectReference? _inputWatcher;
    private bool LocalGamepad { get; set; }
    private int Capacity { get; set; } = 6;
    private string InvitationMode { get; set; } = "personal";
    private string ServerAddress { get; set; } = "";
    [Inject] private Microsoft.Extensions.Configuration.IConfiguration Configuration { get; set; } = null!;
    private bool RelayOnly => bool.TryParse(Configuration["RelayOnly"], out var enabled) && enabled;
    private bool UseServer { get; set; }
    private bool Configuring => HostRole && !Session.Active && _rendezvous == null;
    private Rendezvous? _rendezvous;
    private Callsign? _serverCaptain;
    private bool SecurePage => new Uri(Navigation.Uri).Scheme == "https";

    private void StartRendezvous(SignalRoute route, Guid crew, int captain, CrewCheckpoint? saved)
    {
        _serverCaptain = Callsign.Get(captain);
        _rendezvous = new(Session, route, crew, captain, text => _ = InvokeAsync(() =>
        {
            if (_disposed) return;
            SetNotice(text);
            StateHasChanged();
        }), SetResourceSource, RelayOnly);
        _rendezvous.Start(saved);
        ShowReset = true;
        ShowExchange = false;
        if (HostRole) { Phase = "waiting"; ShowLink(route.Invitation(crew, captain)); }
        else { Phase = "connecting"; ShowOutput = false; }
    }

    private async Task StopRendezvousAsync()
    {
        if (_rendezvous == null) return;
        var current = _rendezvous;
        _rendezvous = null;
        _serverCaptain = null;
        await current.DisposeAsync();
        SetResourceSource(null);
    }

    private void SetResourceSource(string? address) => _ = InvokeAsync(async () =>
    {
        if (!_disposed) await (await Browser.ModuleAsync()).InvokeVoidAsync("useResourceServer", address);
    });

    private bool Shared => InvitationMode == "shared";
    private DotNetObjectReference<App>? _receiver;
    private CrewCheckpoint? _saved;
    private bool _returnPrompt;
    private bool _returnOffer;
    private readonly CancellationTokenSource _stop = new();
    private Task? _maintenance;

    private readonly SemaphoreSlim _saveLock = new(1);

    private async Task<bool> SaveAsync()
    {
        await _saveLock.WaitAsync();
        try
        {
            if (_disposed) return true;
            var data = Session.Checkpoint();
            if (data == null) return true;
            var json = data.ToJson();
            var module = await Browser.ModuleAsync();
            if (data.World is { } frame && data.StartedAt is { } startedAt)
            {
                await module.InvokeVoidAsync("saveWorld", WorldEntry.From(data, frame, startedAt), json, _previousSolo);
                _previousSolo = null;
            }
            if (!Session.Active || Session.Id != data.Crew) return true;
            await module.InvokeVoidAsync("checkpoint", "write", json);
            _saved = data;
            return true;
        }
        catch (JSException error)
        {
            SetNotice($"Не удалось сохранить прогресс: {error.Message}", true);
            StateHasChanged();
            return false;
        }
        finally { _saveLock.Release(); }
    }

    [JSInvokable]
    public Task OnBackground() => SaveAsync();

    private void OnCheckpoint() => _ = InvokeAsync(SaveAsync);

    private async Task MaintainAsync(CancellationToken cancellation)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(3));
        try
        {
            while (await timer.WaitForNextTickAsync(cancellation))
            {
                await Session.ProbeAsync();
                if (Session.Started) await SaveAsync();
            }
        }
        catch (OperationCanceledException) { }
    }

    private async Task ResumeAsync()
    {
        if (_saved == null) return;
        if (_saved.World?.Voyage.Phase == Core.Simulation.Voyages.VoyagePhase.Lost)
        {
            SetNotice("Рейс окончен. Начните новый рейс.", true);
            return;
        }
        if (_saved.Host)
        {
            Session.RestoreHost(_saved);
            HostRole = true;
            ShowReset = true;
            if (Session.Solo) { SetNotice(""); return; }
            Capacity = _saved.Capacity;
            InvitationMode = _saved.Shared ? "shared" : "personal";
            if (_saved.Route is { } route)
            {
                StartRendezvous(route, _saved.Crew, _saved.Captain, _saved);
                return;
            }
            SetNotice("Экипаж восстановлен. Передайте прежним участникам приглашения для возврата.");
        }
        else
        {
            HostRole = false;
            ShowReset = true;
            if (_saved.Route is { } route)
            {
                StartRendezvous(route, _saved.Crew, _saved.Captain, _saved);
                return;
            }
            _returnPrompt = true;
            SetNotice("Получите у хоста приглашение для возврата. Вставьте его в этой вкладке.");
        }
    }

    private Task InviteBackAsync(int name) => RunAsync(async () =>
    {
        ShowLink(await Session.ReturnInviteAsync(name));
        _returnOffer = ShowExchange = true;
        SetNotice($"Отправьте приглашение для возврата игроку {Callsign.Get(name).Name}.");
    });

    private async Task LeaveAsync()
    {
        if (Busy) return;
        Busy = true;
        try { await LeaveWorldAsync(); }
        finally { Busy = false; }
    }

    private async Task LeaveWorldAsync()
    {
        if (!await SaveAsync())
        {
            if (!Session.Solo) return;
            await RefreshWorldsAsync();
            if (SoloWorld == null || SoloWorld.Crew == Session.Id) return;
        }
        await StopRendezvousAsync();
        _previewSeed = Random.Shared.Next();
        await Session.LeaveAsync();
        try
        {
            var module = await Browser.ModuleAsync();
            await module.InvokeVoidAsync("checkpoint", "clear");
            await module.InvokeVoidAsync("clearFragment");
        }
        catch (JSException) { AddDiagnostic("CHECKPOINT_UNAVAILABLE"); }
        _saved = null;
        UseServer = RelayOnly;
        _returnPrompt = _returnOffer = false;
        await SelectRoleAsync(true);
        await RefreshWorldsAsync();
    }

    private bool _scrollMessages;
    private bool _disposed;
    private string? _pendingLocation;
    private readonly Queue<string> _diagnostics = [];

    private bool HostRole { get; set; } = true;
    private bool Busy { get; set; }
    private bool Supported { get; set; } = true;
    private bool Sending { get; set; }
    private bool ControlsLocked => !_ready || Busy || !Supported;
    private string Phase { get; set; } = "idle";
    private bool Connected => Phase == "connected" && (!HostRole || Session.Members.Skip(1).Any());
    private bool ShowInviteTools => !Connected || HostRole && (Session.Started
        ? _rendezvous == null && (Session.Missing.Any() || _returnOffer)
        : Session.CanInvite || Session.CanAccept || Session.GatheringOriginalCrew || Session.Missing.Any());
    private bool ShowExchange { get; set; }
    private bool ShowOutput { get; set; }
    private bool ShowReset { get; set; }
    private string SignalInput { get; set; } = "";
    private string SignalOutput { get; set; } = "";
    private string SignalFeedback { get; set; } = "";
    private bool SignalValid { get; set; }
    private bool InputInvalid { get; set; }
    private string Notice { get; set; } = "";
    private bool NoticeError { get; set; }
    private string MessageText { get; set; } = "";
    private List<ChatMessage> Messages { get; } = [];
    private ElementReference OutputElement;
    private ElementReference MessagesElement;
    private string DiagnosticText => _diagnostics.Count == 0 ? "События соединения появятся здесь. Адреса и содержимое ссылок не записываются." : string.Join('\n', _diagnostics);
    private string StatusLabel => Phase switch
    {
        "gathering" => "Поиск адресов",
        "waiting" when _rendezvous != null => "Ждём попутчика",
        "waiting" => "Ждём ответ",
        "connecting" => "Соединяемся",
        "connected" => $"В эфире · {Session.Members.Count()}/{Session.Capacity}",
        "failed" => "Нет соединения",
        "closed" => "Канал закрыт",
        "disconnected" => "Связь прервана",
        _ => "Нет связи"
    };

    protected override void OnInitialized()
    {
        if (RelayOnly)
        {
            UseServer = true;
            ServerAddress = new Uri(new Uri(Navigation.BaseUri), "/signal").AbsoluteUri;
        }
        Session.StateChanged += OnState;
        Session.Changed += OnCrewChanged;
        Session.CheckpointChanged += OnCheckpoint;
        Session.MessageReceived += OnMessage;
        Session.Failed += OnFailure;
        Session.Diagnostic += OnDiagnostic;
    }

    protected override async Task OnAfterRenderAsync(bool firstRender)
    {
        if (firstRender)
        {
            try
            {
                var module = await Browser.ModuleAsync();
                Supported = await module.InvokeAsync<bool>("supported");
                if (!Supported) SetNotice("Нужен современный браузер с WebRTC и HTTPS. Локально используйте localhost.", true);
                _receiver = DotNetObjectReference.Create(this);
                _inputWatcher = await module.InvokeAsync<IJSObjectReference>("watchInput", _receiver);
                _locationWatcher = await module.InvokeAsync<IJSObjectReference>("watchLocation", _receiver);
                try
                {
                    _saved = CrewLobby.Load(await module.InvokeAsync<string?>("checkpoint", "read"), out var unsupported);
                    if (unsupported) SetNotice(CrewCheckpoint.UnsupportedMessage + " Начните новый рейс.", true);
                }
                catch (JSException) { SetNotice("Хранилище вкладки недоступно.", true); }
                try { await RefreshWorldsAsync(); }
                catch (JSException) { SetNotice("Хранилище миров недоступно в этом браузере.", true); }
                if (_saved is { Host: true, World: { } world } live)
                {
                    var newer = _worlds.FirstOrDefault(w => w.Host && w.Crew == live.Crew && w.Tick > world.Tick);
                    if (newer is { Lost: true }) _saved = null;
                    else if (newer is { CanResume: true }) _saved = await ReadWorldAsync(newer) ?? live;
                }
                _ready = true;
                _maintenance = MaintainAsync(_stop.Token);
                if (Supported && _saved?.Route != null && new Uri(Navigation.Uri).Fragment.Length == 0) await ResumeAsync();
                else await ImportAsync(Navigation.Uri);
            }
            catch (Exception error) { SetNotice(FormatError(error), true); Supported = false; }
            StateHasChanged();
            return;
        }
        if (_scrollMessages)
        {
            _scrollMessages = false;
            await (await Browser.ModuleAsync()).InvokeVoidAsync("scrollToEnd", MessagesElement);
        }
    }
}
