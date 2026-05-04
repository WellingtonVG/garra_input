using System.ComponentModel;
using System.Linq;
using System.Runtime.InteropServices;
using Nefarius.ViGEm.Client;
using Nefarius.ViGEm.Client.Targets;
using Nefarius.ViGEm.Client.Targets.Xbox360;

namespace GarraInputMonitor;

/// <summary>Um controle Xbox 360 virtual via ViGEm Bus (instale o driver Nefarius ViGEm).</summary>
public sealed class ViGEmVirtualXbox360 : IDisposable
{
    private static readonly Lazy<ViGEmVirtualXbox360> Lazy = new(() => new ViGEmVirtualXbox360());
    public static ViGEmVirtualXbox360 Instance => Lazy.Value;

    /// <summary>Slot XInput do pad virtual, quando conhecido; usar para não misturar com o comando físico.</summary>
    public byte? ViGEmXInputUserIndex
    {
        get
        {
            lock (_sync)
                return _viGEmXInputUserIndex;
        }
    }

    /// <summary>True quando o alvo ViGEm está ligado — usado para não preferir o índice 0 ao ler XInput antes de saber o slot virtual.</summary>
    public bool HasConnectedVirtualPad
    {
        get
        {
            lock (_sync)
                return _pad != null && !_disposed;
        }
    }

    /// <summary>Lê um comando XInput para fundir com HID sem tomar o estado do próprio pad virtual.</summary>
    public static bool TryGetPhysicalXInputForPanelMerge(out XInput.XINPUT_GAMEPAD gp)
    {
        var inst = Instance;
        ushort mirrorBits;
        lock (inst._sync)
            mirrorBits = inst._mirrorHoldMaskApplied;
        uint? skip = inst.ViGEmXInputUserIndex.HasValue ? (uint?)inst.ViGEmXInputUserIndex.Value : null;
        var prefer123 = inst.HasConnectedVirtualPad && !inst.ViGEmXInputUserIndex.HasValue;
        return XInput.TryGetPhysicalGamepadDisambiguated(skip, prefer123, mirrorBits, out gp);
    }

    private static readonly object InitGate = new();

    private readonly object _sync = new();
    private ViGEmClient? _client;
    private IXbox360Controller? _pad;
    private bool _connected;
    private bool _disposed;
    private bool _pulseUnavailableLogged;
    private ushort _mirrorHoldMaskApplied;
    private bool _mirrorHoldMaskInitialized;
    /// <summary>Índice XInput atribuído ao pad virtual (notificação ViGEm); ignorar ao ler o comando físico.</summary>
    private byte? _viGEmXInputUserIndex;

    public void TryInitialize(Action<string>? log)
    {
        lock (_sync)
        {
            if (_disposed)
                return;
            if (_client != null)
                return;
        }

        lock (InitGate)
        {
            lock (_sync)
            {
                if (_disposed)
                    return;
                if (_client != null)
                    return;
            }

            // Connect() pode demorar ou accionar callbacks — nunca dentro de lock(_sync) ou a UI trava ao arranque.
            ViGEmClient? client = null;
            IXbox360Controller? pad = null;
            try
            {
                client = new ViGEmClient();
                pad = client.CreateXbox360Controller();
                pad.AutoSubmitReport = true;
                pad.Connect();
            }
            catch (Exception ex)
            {
                lock (_sync)
                {
                    if (_disposed)
                    {
                        SafeDisposeCreated(ref pad, ref client);
                        return;
                    }

                    if (_client != null)
                    {
                        SafeDisposeCreated(ref pad, ref client);
                        return;
                    }

                    if (TryCommitAfterBenignConnectFailure(ex, client, pad, log))
                        return;

                    log?.Invoke($"[ViGEm] Falha ao conectar o pad virtual: {FormatViGEmException(ex)}");
                    SafeDisposeCreated(ref pad, ref client);
                }

                return;
            }

            lock (_sync)
            {
                if (_disposed)
                {
                    SafeDisposeCreated(ref pad, ref client);
                    return;
                }

                if (_client != null)
                {
                    SafeDisposeCreated(ref pad, ref client);
                    return;
                }

                _client = client;
                _pad = pad;
                _viGEmXInputUserIndex = null;
                pad!.FeedbackReceived += OnXbox360Feedback;
                _connected = true;
                TrySubmitPadReports(log);
                TryLearnViGEmSlotFromTarget();
                log?.Invoke("[ViGEm] Controle Xbox 360 virtual conectado.");
            }
        }
    }

    private void OnXbox360Feedback(object? sender, Xbox360FeedbackReceivedEventArgs e)
    {
        // O terceiro campo do callback nativo é o índice do jogador; exposto como LedNumber na API .NET.
        lock (_sync)
            _viGEmXInputUserIndex = e.LedNumber;
    }

    private void TryLearnViGEmSlotFromTarget()
    {
        if (_viGEmXInputUserIndex.HasValue || _pad == null)
            return;
        try
        {
            var idx = _pad.UserIndex;
            if (idx is >= 0 and <= 3)
                _viGEmXInputUserIndex = (byte)idx;
        }
        catch
        {
            /* índice ainda não atribuído pelo sistema */
        }
    }

    /// <summary>
    /// Connect() por vezes lança Win32Exception com código 0 — mensagem localizada “…concluída com êxito.”.
    /// O dispositivo já está criado; tratamos como sucesso e efetuamos commit.
    /// </summary>
    private bool TryCommitAfterBenignConnectFailure(
        Exception ex,
        ViGEmClient? client,
        IXbox360Controller? pad,
        Action<string>? log)
    {
        if (client == null || pad == null)
            return false;
        if (!LooksLikeWin32SuccessNoise(ex))
            return false;

        _client = client;
        _pad = pad;
        _viGEmXInputUserIndex = null;
        pad.FeedbackReceived += OnXbox360Feedback;
        _connected = true;
        TrySubmitPadReports(log);
        TryLearnViGEmSlotFromTarget();
        log?.Invoke("[ViGEm] Controle Xbox 360 virtual conectado (driver respondeu; aviso Win32 ignorado).");
        return true;
    }

    private static bool LooksLikeWin32SuccessNoise(Exception ex)
    {
        foreach (var e in WalkExceptions(ex))
        {
            if (e is Win32Exception w32 && w32.NativeErrorCode == 0)
                return true;
            if (e is COMException com && com.ErrorCode == 0)
                return true;

            var m = e.Message;
            if (m.Contains("concluída com êxito", StringComparison.OrdinalIgnoreCase))
                return true;
            if (m.Contains("completed successfully", StringComparison.OrdinalIgnoreCase))
                return true;
            if (m.Contains("The operation completed successfully", StringComparison.OrdinalIgnoreCase))
                return true;
        }

        return false;
    }

    /// <summary>Raiz, <see cref="AggregateException"/> (aplainado) e cadeia de <see cref="Exception.InnerException"/>.</summary>
    private static IEnumerable<Exception> WalkExceptions(Exception ex)
    {
        if (ex is AggregateException agg)
        {
            foreach (var inner in agg.Flatten().InnerExceptions)
            {
                foreach (var e in WalkSingleChain(inner))
                    yield return e;
            }

            yield break;
        }

        foreach (var e in WalkSingleChain(ex))
            yield return e;
    }

    private static IEnumerable<Exception> WalkSingleChain(Exception ex)
    {
        for (Exception? e = ex; e != null; e = e.InnerException)
            yield return e;
    }

    private static string FormatViGEmException(Exception ex)
    {
        var parts = WalkExceptions(ex)
            .Select(e => $"{e.GetType().Name}: {e.Message}")
            .Distinct()
            .ToArray();
        return string.Join(" || ", parts);
    }

    private static void SafeDisposeCreated(ref IXbox360Controller? pad, ref ViGEmClient? client)
    {
        try
        {
            pad?.Disconnect();
        }
        catch
        {
            /* ignore */
        }

        pad = null;
        try
        {
            client?.Dispose();
        }
        catch
        {
            /* ignore */
        }

        client = null;
    }

    /// <summary>
    /// Pressiona os botões em <paramref name="wButtonsMask"/> (bits XInput), mantém brevemente e solta (release com máscara 0).
    /// </summary>
    public void PulseButtons(ushort wButtonsMask, Action<string>? log)
    {
        if (wButtonsMask == 0)
            return;

        const int pressHoldMs = 90;

        TryInitialize(log);

        lock (_sync)
        {
            if (_disposed)
                return;
            if (_pad == null)
            {
                if (!_pulseUnavailableLogged)
                {
                    _pulseUnavailableLogged = true;
                    log?.Invoke("[ViGEm] Pulso ignorado: pad virtual não disponível (ViGEm Bus / permissões).");
                }

                return;
            }

            _pulseUnavailableLogged = false;

            _pad.SetButtonsFull(wButtonsMask);
            TrySubmitPadReports(log);
        }

        Thread.Sleep(pressHoldMs);

        lock (_sync)
        {
            if (_pad != null)
            {
                // Repor o espelho contínuo; não forçar 0 (senão apaga o hold enquanto o gatilho continua activo).
                var restore = _mirrorHoldMaskInitialized ? _mirrorHoldMaskApplied : (ushort)0;
                _pad.SetButtonsFull(restore);
                TrySubmitPadReports(log);
            }
        }
    }

    /// <summary>
    /// Mantém os botões digitais do pad virtual alinhados ao físico: chamar a cada frame com a máscara XInput desejada (0 = soltar tudo).
    /// </summary>
    public void SetMirrorHoldMask(ushort wButtonsMask, Action<string>? log)
    {
        TryInitialize(log);

        lock (_sync)
        {
            if (_disposed)
                return;
            if (_pad == null)
                return;

            // Não saltar envios repetidos: no mesmo índice XInput que o ViGEm, o painel precisa do comando físico
            // estável; reforçar Submit ajuda a manter o hold contínuo.

            _mirrorHoldMaskInitialized = true;
            _mirrorHoldMaskApplied = wButtonsMask;
            _pad.SetButtonsFull(wButtonsMask);
            TrySubmitPadReports(log);
            TryLearnViGEmSlotFromTarget();
            _pulseUnavailableLogged = false;
        }
    }

    /// <summary>Envia o estado actual ao driver (necessário em alguns sistemas mesmo com <see cref="IVirtualGamepad.AutoSubmitReport"/>).</summary>
    private void TrySubmitPadReports(Action<string>? log)
    {
        if (_pad is not IVirtualGamepad vg)
            return;

        try
        {
            vg.SubmitReport();
        }
        catch (Exception ex)
        {
            log?.Invoke($"[ViGEm] SubmitReport: {FormatViGEmException(ex)}");
        }
    }

    public void Dispose()
    {
        lock (_sync)
        {
            if (_disposed)
                return;
            _disposed = true;
            DisposeClientOnly();
        }
    }

    private void DisposeClientOnly()
    {
        try
        {
            if (_pad != null)
                _pad.FeedbackReceived -= OnXbox360Feedback;
        }
        catch
        {
            /* ignore */
        }

        try
        {
            _pad?.Disconnect();
        }
        catch
        {
            /* ignore */
        }

        _pad = null;
        _connected = false;
        _mirrorHoldMaskInitialized = false;
        _viGEmXInputUserIndex = null;
        try
        {
            _client?.Dispose();
        }
        catch
        {
            /* ignore */
        }

        _client = null;
    }
}
