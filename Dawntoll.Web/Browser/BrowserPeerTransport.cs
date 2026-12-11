using Dawntoll.Core.Networking;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.JSInterop;

namespace Dawntoll.Web.Browser;

public sealed record PeerSnapshot(string Connection = "new", string Ice = "new", string Gathering = "new", string Signaling = "stable", string Channel = "absent", string LocalSdp = "")
{
    public string[] Candidates => Regex.Matches(LocalSdp, @" typ (host|srflx|prflx|relay)\b").Select(match => match.Groups[1].Value).Distinct().ToArray();
}

public sealed class BrowserPeerTransport(BrowserBridge bridge, bool relayOnly = false) : IPeerTransport
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private IJSObjectReference? _peer;
    private DotNetObjectReference<BrowserPeerTransport>? _receiver;
    private TaskCompletionSource _gathered = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private CancellationTokenSource? _deadline;
    private PeerSnapshot _snapshot = new();
    private readonly HashSet<int> _stunErrors = [];
    private bool _disposed;
    private bool _opened;
    private bool _failed;

    public event Action<string>? StateChanged;
    public event Action<string>? MessageReceived;
    public event Action<ConnectionFailure>? Failed;
    public event Action<string>? Diagnostic;
    public bool IsOpen => !_disposed && !_failed && _opened;

    private async Task<IJSObjectReference> PeerAsync()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_peer != null) return _peer;
        _receiver = DotNetObjectReference.Create(this);
        var configuration = new { iceServers = new[] { new { urls = "stun:stun.l.google.com:19302" }, new { urls = "stun:stun.cloudflare.com:3478" } } };
        _peer = await (await bridge.ModuleAsync()).InvokeAsync<IJSObjectReference>("createPeer", _receiver, configuration, "dawntoll.control.v1", relayOnly);
        return _peer;
    }

    [JSInvokable]
    public void OnBrowserEvent(string kind, string data)
    {
        if (_disposed) return;
        if (kind == "message") { if (IsOpen) MessageReceived?.Invoke(data); return; }
        if (kind == "stun-error")
        {
            using var document = JsonDocument.Parse(data);
            _stunErrors.Add(document.RootElement.GetProperty("code").GetInt32());
        }
        else _snapshot = JsonSerializer.Deserialize<PeerSnapshot>(data, Json) ?? _snapshot;
        Report(kind);
        if (_snapshot.Gathering == "complete") _gathered.TrySetResult();
        if (_failed) return;
        if (kind == "channel-open")
        {
            _opened = true;
            _deadline?.Cancel();
            StateChanged?.Invoke("connected");
        }
        else if (kind == "channel-close") Fail("CHANNEL_CLOSED", _opened ? "Канал сообщений закрылся после подключения. Участник мог закрыть вкладку или потерять сеть. Нужен новый обмен ссылками." : "Канал сообщений закрылся до завершения подключения. Создайте новое приглашение.");
        else if (kind == "channel-error") Fail("CHANNEL_ERROR", "Браузер сообщил об ошибке канала данных. Создайте новое приглашение.");
        else if (_snapshot.Connection == "failed")
            Fail(_opened ? "CONNECTION_LOST" : _snapshot.Ice == "failed" ? "ICE_FAILED" : "TRANSPORT_FAILED", _opened ? "Ранее открытое соединение потеряно. Браузер сообщил о сбое транспорта. Нужен новый обмен ссылками." : _snapshot.Ice == "failed" ? "Проверка маршрутов ICE завершилась неудачно. Доступный прямой маршрут не найден. Браузер не раскрывает точную причину." : "Защищённый транспорт WebRTC не установился. Создайте новое приглашение.");
        else if (kind == "connectionstatechange")
        {
            if (_snapshot.Connection != "connected" || IsOpen) StateChanged?.Invoke(_snapshot.Connection);
        }
    }

    private void Report(string kind) => Diagnostic?.Invoke(JsonSerializer.Serialize(new { Event = kind, _snapshot.Connection, _snapshot.Ice, _snapshot.Gathering, _snapshot.Signaling, _snapshot.Channel, _snapshot.Candidates, StunErrors = _stunErrors }, Json));

    private void Fail(string code, string message)
    {
        if (_disposed || _failed) return;
        _failed = true;
        _deadline?.Cancel();
        StateChanged?.Invoke("failed");
        Report(code);
        Failed?.Invoke(new(code, message));
    }

    private async Task<SessionDescription> GatherAsync(string method, SessionDescription? description = null)
    {
        var peer = await PeerAsync();
        _gathered = new(TaskCreationOptions.RunContinuationsAsynchronously);
        try
        {
            _snapshot = description == null ? await peer.InvokeAsync<PeerSnapshot>(method) : await peer.InvokeAsync<PeerSnapshot>(method, description);
            if (_snapshot.Gathering == "complete") _gathered.TrySetResult();
            await _gathered.Task.WaitAsync(TimeSpan.FromSeconds(30));
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (_failed) throw new ConnectionException("TRANSPORT_FAILED", "Транспорт завершился с ошибкой во время создания ссылки. Создайте новое приглашение.");
            var result = await peer.InvokeAsync<SessionDescription>("description");
            if (!result.Sdp.Contains("a=candidate:", StringComparison.Ordinal)) throw new ConnectionException("ICE_NO_CANDIDATES", "Браузер не предоставил ни одного сетевого адреса. Проверьте ограничения WebRTC.");
            Report("addresses-ready");
            return result;
        }
        catch (TimeoutException) { throw new ConnectionException("ICE_GATHER_TIMEOUT", $"Сбор адресов не завершился за 30 секунд. Коды STUN: {string.Join(", ", _stunErrors)}. Проверьте сеть и повторите создание ссылки."); }
        catch (JSException error) { throw new ConnectionException(method == "answer" ? "SDP_REJECTED" : "BROWSER_PEER_ERROR", $"Браузер отклонил операцию WebRTC: {error.Message}"); }
    }

    public Task<SessionDescription> OfferAsync() => GatherAsync("offer");
    public Task<SessionDescription> AnswerAsync(SessionDescription description) => GatherAsync("answer", description);

    public async Task AcceptAsync(SessionDescription description)
    {
        try { _snapshot = await (await PeerAsync()).InvokeAsync<PeerSnapshot>("accept", description); }
        catch (JSException error) { throw new ConnectionException("SDP_REJECTED", $"Браузер отклонил параметры ответа: {error.Message}"); }
        if (IsOpen || _failed) return;
        _deadline?.Cancel();
        _deadline = new();
        _ = WatchAsync(_deadline.Token);
    }

    private async Task WatchAsync(CancellationToken cancellation)
    {
        try
        {
            await Task.Delay(TimeSpan.FromSeconds(45), cancellation);
            if (IsOpen || _disposed || _failed) return;
            var routeReady = _snapshot.Ice is "connected" or "completed";
            Fail(routeReady ? "CHANNEL_OPEN_TIMEOUT" : "ICE_CONNECT_TIMEOUT", routeReady ? "Маршрут ICE найден, но канал сообщений не открылся за 45 секунд. Нужен новый обмен ссылками." : "За 45 секунд после принятия ответа не найден рабочий маршрут ICE. Убедитесь, что обе исходные вкладки открыты. Браузер не раскрывает точную причину.");
            if (_peer != null) await _peer.InvokeVoidAsync("dispose");
        }
        catch (OperationCanceledException) { }
        catch (JSException error) { Diagnostic?.Invoke($"Ошибка закрытия транспорта: {error.GetType().Name}"); }
    }

    public async Task SendAsync(string payload)
    {
        if (!IsOpen || _peer == null) throw new ConnectionException("CHANNEL_NOT_OPEN", "Сообщение не отправлено: канал данных закрыт или ещё не открыт.");
        if (await _peer.InvokeAsync<int>("bufferedAmount") > 65536) throw new ConnectionException("CHANNEL_BACKPRESSURE", "Очередь канала заполнена. Повторите отправку через секунду.");
        try { await _peer.InvokeVoidAsync("send", payload); }
        catch (JSException) { throw new ConnectionException("CHANNEL_SEND_FAILED", "Браузер не смог отправить сообщение в канал."); }
    }

    public async ValueTask DisposeAsync()
    {
        if (_disposed) return;
        _disposed = true;
        _deadline?.Cancel();
        _deadline?.Dispose();
        _gathered.TrySetCanceled();
        if (_peer != null)
        {
            try { await _peer.InvokeVoidAsync("dispose"); await _peer.DisposeAsync(); }
            catch (JSDisconnectedException) { }
        }
        _receiver?.Dispose();
    }
}
