using System.Collections.Concurrent;
using System.Diagnostics;
using Microsoft.Win32.SafeHandles;

namespace Ludo.Input;

[Flags]
public enum Btn : uint
{
    None = 0,
    Up = 1, Down = 2, Left = 4, Right = 8,
    A = 16, B = 32, X = 64, Y = 128,
    LB = 256, RB = 512, LT = 1024, RT = 2048,
    Start = 4096, Back = 8192, Guide = 16384,
}

public enum PadKind { Xbox, PlayStation }

/// <summary>
/// Lê controles Xbox (XInput, inclusive o botão Guide) e controles Sony (DualSense, DualSense Edge
/// e DualShock 4, direto pelo HID, inclusive o botão PS). Funciona com o Ludo em segundo plano.
/// </summary>
public sealed class ControllerService : IDisposable
{
    public event Action<Btn, PadKind, bool>? Pressed;   // botão, tipo, é repetição
    public event Action<PadKind>? GuidePressed;
    public event Action? DevicesChanged;
    /// <summary>A combinação de fechar jogo foi segurada pelo tempo configurado.</summary>
    public event Action<PadKind>? CloseComboHeld;

    /// <summary>Botões que, segurados juntos, fecham o jogo. None desliga.</summary>
    public Btn CloseCombo { get; set; } = Btn.Back | Btn.Start;
    public int CloseHoldMs { get; set; } = 1500;

    public PadKind? LastKind { get; private set; }
    public int ConnectedCount => _current.Count;

    private readonly ConcurrentDictionary<string, (Btn State, PadKind Kind)> _current = new();
    private readonly Dictionary<string, Btn> _prev = new();
    private readonly Dictionary<(string, Btn), long> _repeatAt = new();
    private readonly Dictionary<Btn, (string Src, long T)> _lastEmit = new();
    private readonly ConcurrentDictionary<string, SonyPad> _sony = new();
    private readonly Dictionary<string, long> _sonyRetry = new();
    private readonly bool[] _xConnected = new bool[4];
    private readonly long[] _xNextProbe = new long[4];
    private bool _xinputEx = true, _xinputOk = true;
    private long _lastGuide = -10_000;
    private long _lastCombo = -10_000;
    private readonly Dictionary<string, long> _holdStart = new();
    private Thread? _thread;
    private volatile bool _running;

    private static readonly Btn[] AllButtons = Enum.GetValues<Btn>().Where(b => b != Btn.None).ToArray();
    private const Btn Directions = Btn.Up | Btn.Down | Btn.Left | Btn.Right;

    public void Start()
    {
        if (_running) return;
        _running = true;
        _thread = new Thread(Loop) { IsBackground = true, Name = "Ludo.Controles" };
        _thread.Start();
    }

    private void Loop()
    {
        var sw = Stopwatch.StartNew();
        long nextHidScan = 0;
        while (_running)
        {
            long now = sw.ElapsedMilliseconds;
            try
            {
                PollXInput(now);
                if (now >= nextHidScan)
                {
                    ScanSony(now);
                    nextHidScan = now + 3000;
                }
                Process(now);
            }
            catch (Exception ex)
            {
                Log.Error("Controles", ex);
                Thread.Sleep(500);
            }
            Thread.Sleep(8);
        }
    }

    // ---------------- XInput (Xbox e compatíveis) ----------------

    private void PollXInput(long now)
    {
        if (!_xinputOk) return;
        for (uint i = 0; i < 4; i++)
        {
            // Consultar slots vazios é caro; testamos a cada 2 s.
            if (!_xConnected[i] && now < _xNextProbe[i]) continue;

            uint r;
            Native.XInputState st;
            try
            {
                r = _xinputEx ? Native.XInputGetStateEx(i, out st) : Native.XInputGetState(i, out st);
            }
            catch (EntryPointNotFoundException)
            {
                _xinputEx = false; // sem o Guide, mas o resto funciona
                return;
            }
            catch (DllNotFoundException)
            {
                _xinputOk = false;
                return;
            }

            var key = "x" + i;
            if (r != 0)
            {
                if (_xConnected[i])
                {
                    _xConnected[i] = false;
                    _current.TryRemove(key, out _);
                    DevicesChanged?.Invoke();
                }
                _xNextProbe[i] = now + 2000;
                continue;
            }

            if (!_xConnected[i])
            {
                _xConnected[i] = true;
                DevicesChanged?.Invoke();
            }
            _current[key] = (MapXInput(st.Gamepad), PadKind.Xbox);
        }
    }

    private static Btn MapXInput(Native.XInputGamepad g)
    {
        var w = g.wButtons;
        Btn b = Btn.None;
        if ((w & 0x0001) != 0) b |= Btn.Up;
        if ((w & 0x0002) != 0) b |= Btn.Down;
        if ((w & 0x0004) != 0) b |= Btn.Left;
        if ((w & 0x0008) != 0) b |= Btn.Right;
        if ((w & 0x0010) != 0) b |= Btn.Start;
        if ((w & 0x0020) != 0) b |= Btn.Back;
        if ((w & 0x0100) != 0) b |= Btn.LB;
        if ((w & 0x0200) != 0) b |= Btn.RB;
        if ((w & 0x0400) != 0) b |= Btn.Guide;
        if ((w & 0x1000) != 0) b |= Btn.A;
        if ((w & 0x2000) != 0) b |= Btn.B;
        if ((w & 0x4000) != 0) b |= Btn.X;
        if ((w & 0x8000) != 0) b |= Btn.Y;
        if (g.bLeftTrigger > 120) b |= Btn.LT;
        if (g.bRightTrigger > 120) b |= Btn.RT;
        const int dz = 18000;
        if (g.sThumbLX < -dz) b |= Btn.Left;
        if (g.sThumbLX > dz) b |= Btn.Right;
        if (g.sThumbLY > dz) b |= Btn.Up;
        if (g.sThumbLY < -dz) b |= Btn.Down;
        return b;
    }

    // ---------------- HID (PlayStation) ----------------

    private void ScanSony(long now)
    {
        List<string> paths;
        try { paths = Native.HidDevicePaths(); }
        catch (Exception ex) { Log.Error("HID", ex); return; }

        foreach (var path in paths)
        {
            var key = path.ToLowerInvariant();
            if (!key.Contains("054c")) continue; // Sony
            if (_sony.ContainsKey(key)) continue;
            if (_sonyRetry.TryGetValue(key, out var retry) && now < retry) continue;

            var pad = SonyPad.TryOpen(path);
            if (pad == null)
            {
                _sonyRetry[key] = now + 30_000;
                continue;
            }

            _sony[key] = pad;
            var src = "ps:" + key;
            pad.StateChanged += b => _current[src] = (b, PadKind.PlayStation);
            pad.Closed += () =>
            {
                _sony.TryRemove(key, out _);
                _current.TryRemove(src, out _);
                DevicesChanged?.Invoke();
            };
            _current[src] = (Btn.None, PadKind.PlayStation);
            pad.Start();
            Log.Info($"Controle Sony conectado ({pad.Description})");
            DevicesChanged?.Invoke();
        }
    }

    // ---------------- Transformação em eventos ----------------

    private void Process(long now)
    {
        foreach (var src in _prev.Keys.ToList())
            if (!_current.ContainsKey(src)) { _prev.Remove(src); _holdStart.Remove(src); }

        foreach (var (src, (state, kind)) in _current)
        {
            _prev.TryGetValue(src, out var prev);
            var pressed = state & ~prev;

            foreach (var bit in AllButtons)
            {
                if ((pressed & bit) != 0)
                {
                    Emit(bit, kind, src, now, false);
                    if ((bit & Directions) != 0) _repeatAt[(src, bit)] = now + 380;
                }
                else if ((bit & Directions) != 0 && (state & bit) != 0 && (prev & bit) != 0)
                {
                    if (_repeatAt.TryGetValue((src, bit), out var at) && now >= at)
                    {
                        Emit(bit, kind, src, now, true);
                        _repeatAt[(src, bit)] = now + 95;
                    }
                }
            }
            _prev[src] = state;
            CheckCombo(src, state, kind, now);
        }
    }

    private void CheckCombo(string src, Btn state, PadKind kind, long now)
    {
        var combo = CloseCombo;
        if (combo == Btn.None || (state & combo) != combo)
        {
            _holdStart.Remove(src);
            return;
        }
        if (!_holdStart.TryGetValue(src, out var since))
        {
            _holdStart[src] = now;
            return;
        }
        if (since < 0 || now - since < CloseHoldMs) return;
        _holdStart[src] = -1; // dispara uma vez por aperto; é preciso soltar para repetir
        // O mesmo controle visto por dois caminhos não fecha duas vezes.
        if (now - _lastCombo < 3000) return;
        _lastCombo = now;
        CloseComboHeld?.Invoke(kind);
    }

    private void Emit(Btn bit, PadKind kind, string src, long now, bool repeat)
    {
        // Mesmo controle visto por dois caminhos (ex.: DualSense + emulação XInput do Steam/DS4Windows):
        // o mesmo botão vindo de outra fonte em menos de 90 ms é ignorado.
        if (!repeat && _lastEmit.TryGetValue(bit, out var last) && last.Src != src && now - last.T < 90) return;
        _lastEmit[bit] = (src, now);

        if (LastKind != kind)
        {
            LastKind = kind;
            DevicesChanged?.Invoke();
        }

        if (bit == Btn.Guide)
        {
            if (now - _lastGuide < 450) return;
            _lastGuide = now;
            GuidePressed?.Invoke(kind);
            return;
        }
        Pressed?.Invoke(bit, kind, repeat);
    }

    public void Dispose()
    {
        _running = false;
        foreach (var p in _sony.Values) p.Dispose();
    }
}

/// <summary>Leitura direta dos relatórios HID de DualSense / DualSense Edge / DualShock 4.</summary>
internal sealed class SonyPad : IDisposable
{
    public event Action<Btn>? StateChanged;
    public event Action? Closed;
    public string Description { get; }

    private readonly SafeFileHandle _handle;
    private readonly int _reportLength;
    private readonly bool _dualSense;
    private readonly bool _bluetooth;
    private volatile bool _open = true;
    private Btn _last = (Btn)uint.MaxValue;

    private static readonly HashSet<ushort> DualSensePids = new() { 0x0CE6, 0x0DF2 };
    private static readonly HashSet<ushort> DualShockPids = new() { 0x05C4, 0x09CC, 0x0BA0 };

    private SonyPad(SafeFileHandle h, int len, bool ds, bool bt, string desc)
    {
        _handle = h; _reportLength = len; _dualSense = ds; _bluetooth = bt; Description = desc;
    }

    public static SonyPad? TryOpen(string path)
    {
        // 1) Abre sem acesso só para ler VID/PID e o tipo de coleção.
        using (var probe = Native.CreateFile(path, 0, 3, IntPtr.Zero, 3, 0, IntPtr.Zero))
        {
            if (probe.IsInvalid) return null;
            var attr = new Native.HiddAttributes { Size = System.Runtime.InteropServices.Marshal.SizeOf<Native.HiddAttributes>() };
            if (!Native.HidD_GetAttributes(probe, ref attr) || attr.VendorID != 0x054C) return null;

            bool ds = DualSensePids.Contains(attr.ProductID);
            if (!ds && !DualShockPids.Contains(attr.ProductID)) return null;

            if (!Native.HidD_GetPreparsedData(probe, out var pd)) return null;
            Native.HidpCaps caps;
            try { Native.HidP_GetCaps(pd, out caps); }
            finally { Native.HidD_FreePreparsedData(pd); }
            if (caps.UsagePage != 0x01 || caps.Usage != 0x05) return null; // só a coleção "gamepad"

            // 2) Abre para leitura, compartilhado (o jogo/Steam continuam podendo usar o controle).
            var h = Native.CreateFile(path, 0x80000000 /* GENERIC_READ */, 3, IntPtr.Zero, 3, 0, IntPtr.Zero);
            if (h.IsInvalid) return null;

            bool bt = path.Contains("00001124-0000-1000-8000-00805f9b34fb", StringComparison.OrdinalIgnoreCase)
                      || (ds && caps.InputReportByteLength != 64);
            var name = ds ? (attr.ProductID == 0x0DF2 ? "DualSense Edge" : "DualSense") : "DualShock 4";
            return new SonyPad(h, Math.Max((int)caps.InputReportByteLength, 64), ds, bt,
                name + (bt ? " via Bluetooth" : " via USB"));
        }
    }

    public void Start() => new Thread(ReadLoop) { IsBackground = true, Name = "Ludo." + Description }.Start();

    private void ReadLoop()
    {
        var buf = new byte[_reportLength];
        try
        {
            while (_open)
            {
                if (!Native.ReadFile(_handle, buf, buf.Length, out int n, IntPtr.Zero) || n <= 0) break;
                var b = Parse(buf, n);
                if (b is Btn state && state != _last)
                {
                    _last = state;
                    StateChanged?.Invoke(state);
                }
            }
        }
        catch (Exception ex) { Log.Error("Leitura HID", ex); }
        finally
        {
            _open = false;
            _handle.Dispose();
            Closed?.Invoke();
        }
    }

    private Btn? Parse(byte[] r, int n)
    {
        int sx, bb; // índice do analógico esquerdo e do primeiro byte de botões
        switch (r[0])
        {
            case 0x01 when _dualSense && !_bluetooth: sx = 1; bb = 8; break;  // DualSense USB
            case 0x01: sx = 1; bb = 5; break;                                  // modo simples (BT) / DS4 USB
            case 0x31 when _dualSense: sx = 2; bb = 9; break;                  // DualSense BT completo
            case 0x11 when !_dualSense: sx = 3; bb = 7; break;                 // DS4 BT completo
            default: return null;
        }
        if (bb + 2 >= n) return null;

        Btn b = Btn.None;
        byte b0 = r[bb], b1 = r[bb + 1], b2 = r[bb + 2];
        switch (b0 & 0x0F)
        {
            case 0: b |= Btn.Up; break;
            case 1: b |= Btn.Up | Btn.Right; break;
            case 2: b |= Btn.Right; break;
            case 3: b |= Btn.Down | Btn.Right; break;
            case 4: b |= Btn.Down; break;
            case 5: b |= Btn.Down | Btn.Left; break;
            case 6: b |= Btn.Left; break;
            case 7: b |= Btn.Up | Btn.Left; break;
        }
        if ((b0 & 0x10) != 0) b |= Btn.X;      // quadrado
        if ((b0 & 0x20) != 0) b |= Btn.A;      // xis
        if ((b0 & 0x40) != 0) b |= Btn.B;      // círculo
        if ((b0 & 0x80) != 0) b |= Btn.Y;      // triângulo
        if ((b1 & 0x01) != 0) b |= Btn.LB;
        if ((b1 & 0x02) != 0) b |= Btn.RB;
        if ((b1 & 0x04) != 0) b |= Btn.LT;
        if ((b1 & 0x08) != 0) b |= Btn.RT;
        if ((b1 & 0x10) != 0) b |= Btn.Back;   // Create / Share
        if ((b1 & 0x20) != 0) b |= Btn.Start;  // Options
        if ((b2 & 0x01) != 0) b |= Btn.Guide;  // botão PS
        if ((b2 & 0x02) != 0) b |= Btn.Back;   // touchpad

        byte lx = r[sx], ly = r[sx + 1];
        if (lx < 50) b |= Btn.Left;
        if (lx > 205) b |= Btn.Right;
        if (ly < 50) b |= Btn.Up;
        if (ly > 205) b |= Btn.Down;
        return b;
    }

    public void Dispose()
    {
        _open = false;
        _handle.Dispose();
    }
}
