using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows.Forms;

static class N
{
    [StructLayout(LayoutKind.Sequential)] public struct RECT { public int L, T, R, B; }
    [StructLayout(LayoutKind.Sequential)] public struct POINT { public int X, Y; }
    public delegate void WinEventProc(IntPtr hook, uint ev, IntPtr hwnd, int idObject, int idChild, uint thread, uint time);

    [DllImport("user32.dll")] public static extern IntPtr SetWinEventHook(uint min, uint max, IntPtr hmod, WinEventProc proc, uint pid, uint tid, uint flags);
    [DllImport("user32.dll")] public static extern bool UnhookWinEvent(IntPtr hook);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern int GetClassName(IntPtr h, StringBuilder s, int n);
    [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h, out RECT r);
    [DllImport("user32.dll")] public static extern bool GetCursorPos(out POINT p);
    [DllImport("user32.dll")] public static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int w, int hgt, uint flags);
    [DllImport("user32.dll")] public static extern bool ShowWindow(IntPtr h, int cmd);
    [DllImport("user32.dll")] public static extern bool IsIconic(IntPtr h);
    [DllImport("user32.dll")] public static extern bool IsZoomed(IntPtr h);
    [DllImport("user32.dll")] public static extern bool IsWindow(IntPtr h);
    [DllImport("user32.dll")] public static extern bool SetProcessDpiAwarenessContext(IntPtr ctx);
    [DllImport("user32.dll")] public static extern uint GetDpiForWindow(IntPtr h);
    [DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
    [DllImport("dwmapi.dll")] public static extern int DwmGetWindowAttribute(IntPtr h, int attr, out RECT r, int size);

    public const uint EVENT_SYSTEM_FOREGROUND = 0x3, EVENT_SYSTEM_MOVESIZESTART = 0xA, EVENT_SYSTEM_MOVESIZEEND = 0xB, EVENT_OBJECT_DESTROY = 0x8001, EVENT_OBJECT_SHOW = 0x8002, EVENT_OBJECT_LOCATIONCHANGE = 0x800B;
    public const uint WINEVENT_OUTOFCONTEXT = 0, WINEVENT_SKIPOWNPROCESS = 2;
    public const uint SWP_NOSIZE = 0x1, SWP_NOMOVE = 0x2, SWP_NOZORDER = 0x4, SWP_NOACTIVATE = 0x10, SWP_SHOWWINDOW = 0x40;
    public static readonly IntPtr HWND_TOPMOST = new IntPtr(-1);
    public const int SW_HIDE = 0, SW_SHOWNOACTIVATE = 4, SW_SHOWMINNOACTIVE = 7, SW_RESTORE = 9;
    public const int DWMWA_EXTENDED_FRAME_BOUNDS = 9;

    public static bool IsMintty(IntPtr h)
    {
        var s = new StringBuilder(64);
        GetClassName(h, s, 64);
        return s.ToString() == "mintty";
    }
}

[ComImport, Guid("56FDF342-FD6D-11d0-958A-006097C9A090"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
interface ITaskbarList { void HrInit(); void AddTab(IntPtr h); void DeleteTab(IntPtr h); void ActivateTab(IntPtr h); void SetActiveAlt(IntPtr h); }

[ComImport, Guid("56FDF344-FD6D-11d0-958A-006097C9A090")]
class TaskbarList { }

// working time of the Claude Code sessions running in docked windows, read from their transcripts
class AgentTime
{
    public class Log { public long Offset; public DateTime Last; public bool Working; }

    static readonly TimeSpan Gap = TimeSpan.FromMinutes(15);
    static readonly Regex TypeRx = new Regex("\"type\":\"(user|assistant)\""), TsRx = new Regex("\"timestamp\":\"([^\"]+)\""),
        StopRx = new Regex("\"stop_reason\":\"(\\w+)\""), SidRx = new Regex("\"sessionId\":\"([0-9a-f-]+)\"");
    static readonly string Home = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".claude");
    readonly string store = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "BashDock", "agent-time.txt");
    readonly Dictionary<string, Log> logs = new Dictionary<string, Log>();
    readonly SortedDictionary<string, double> days = new SortedDictionary<string, double>();
    DateTime lastPoll = DateTime.UtcNow;
    public double Today, Total;

    public AgentTime()
    {
        if (File.Exists(store))
            foreach (var l in File.ReadAllLines(store))
            {
                var c = l.Split(' ');
                double v;
                if (c.Length == 2 && double.TryParse(c[1], NumberStyles.Float, CultureInfo.InvariantCulture, out v)) days[c[0]] = v;
            }
        Sum();
    }

    // shortcut: activity since the last poll is lost when the dock closes or an undock lands during a running poll, poll on close if it matters
    public void Update(ICollection<uint> mintty)
    {
        var now = DateTime.UtcNow;
        var seen = new HashSet<string>();
        bool dirty = false;
        if (mintty.Count > 0)
            foreach (var pid in ClaudePids(mintty))
                foreach (var f in Transcripts(pid))
                {
                    seen.Add(f);
                    Log g;
                    long len = new FileInfo(f).Length;
                    // a transcript that already existed is counted from now on, one born since the last poll from its start
                    if (!logs.TryGetValue(f, out g)) logs[f] = g = new Log { Offset = File.GetCreationTimeUtc(f) > lastPoll ? 0 : len };
                    if (len < g.Offset) g.Offset = len;
                    if (len == g.Offset) continue;
                    var buf = new byte[len - g.Offset];
                    int n = 0;
                    using (var fs = new FileStream(f, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                    {
                        fs.Seek(g.Offset, SeekOrigin.Begin);
                        for (int r; n < buf.Length && (r = fs.Read(buf, n, buf.Length - n)) > 0; ) n += r;
                    }
                    int end = n > 0 ? Array.LastIndexOf(buf, (byte)'\n', n - 1) : -1;
                    if (end < 0) continue;
                    g.Offset += end + 1;
                    foreach (var line in Encoding.UTF8.GetString(buf, 0, end).Split('\n'))
                        Feed(g, line, delegate(DateTime a, DateTime b) { Add(days, a, b); dirty = true; });
                }
        foreach (var f in new List<string>(logs.Keys)) if (!seen.Contains(f)) logs.Remove(f);
        lastPoll = now;
        if (dirty) Save();
        Sum();
    }

    // working = from a prompt or tool result until a reply that ends the turn; gaps over 15 minutes are treated as idle
    public static void Feed(Log g, string line, Action<DateTime, DateTime> add)
    {
        Match t = TypeRx.Match(line), s = TsRx.Match(line);
        DateTime ts;
        if (!t.Success || !s.Success || !DateTime.TryParse(s.Groups[1].Value, CultureInfo.InvariantCulture,
            DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out ts)) return;
        if (g.Working && ts > g.Last && ts - g.Last <= Gap) add(g.Last, ts);
        if (ts > g.Last) g.Last = ts;
        if (t.Groups[1].Value == "user") g.Working = true;
        else
        {
            var st = StopRx.Match(line);
            if (st.Success) g.Working = st.Groups[1].Value == "tool_use";
        }
    }

    public static void Add(IDictionary<string, double> days, DateTime a, DateTime b)
    {
        a = a.ToLocalTime();
        b = b.ToLocalTime();
        while (a < b)
        {
            var cut = a.Date.AddDays(1) < b ? a.Date.AddDays(1) : b;
            var k = a.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            double v;
            days.TryGetValue(k, out v);
            days[k] = v + (cut - a).TotalSeconds;
            a = cut;
        }
    }

    // Windows parent ids break inside Git Bash, so the claude -> bash -> mintty chain comes from the MSYS process table
    static List<uint> ClaudePids(ICollection<uint> mintty)
    {
        var psi = new ProcessStartInfo(@"C:\Program Files\Git\usr\bin\ps.exe", "-a") { UseShellExecute = false, RedirectStandardOutput = true, CreateNoWindow = true };
        string text;
        using (var p = Process.Start(psi)) { text = p.StandardOutput.ReadToEnd(); p.WaitForExit(); }
        var procs = new Dictionary<string, string[]>();
        foreach (var l in text.Split('\n'))
        {
            var c = l.Split(new[] { ' ', '\t', '\r' }, StringSplitOptions.RemoveEmptyEntries);
            if (c.Length > 0 && !char.IsDigit(c[0][0])) { var t = new string[c.Length - 1]; Array.Copy(c, 1, t, 0, t.Length); c = t; } // status flag column
            if (c.Length >= 8) procs[c[0]] = c;
        }
        var pids = new List<uint>();
        foreach (var c in procs.Values)
        {
            if (!c[c.Length - 1].EndsWith("/claude")) continue;
            var up = c;
            for (int i = 0; i < 10 && up != null && !up[up.Length - 1].EndsWith("/mintty"); i++)
                if (!procs.TryGetValue(up[1], out up)) up = null;
            uint w, cw;
            if (up != null && uint.TryParse(up[3], out w) && mintty.Contains(w) && uint.TryParse(c[3], out cw)) pids.Add(cw);
        }
        return pids;
    }

    static List<string> Transcripts(uint pid)
    {
        var files = new List<string>();
        var info = Path.Combine(Home, "sessions", pid + ".json");
        if (!File.Exists(info)) return files;
        var m = SidRx.Match(File.ReadAllText(info));
        if (!m.Success) return files;
        string sid = m.Groups[1].Value;
        foreach (var dir in Directory.GetDirectories(Path.Combine(Home, "projects")))
        {
            var f = Path.Combine(dir, sid + ".jsonl");
            if (File.Exists(f)) files.Add(f);
            var sub = Path.Combine(dir, sid, "subagents");
            if (Directory.Exists(sub)) files.AddRange(Directory.GetFiles(sub, "*.jsonl"));
        }
        return files;
    }

    void Save()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(store));
        var sb = new StringBuilder();
        foreach (var kv in days) sb.Append(kv.Key).Append(' ').Append(kv.Value.ToString("0.###", CultureInfo.InvariantCulture)).Append('\n');
        string tmp = store + ".tmp";
        File.WriteAllText(tmp, sb.ToString());
        if (File.Exists(store)) File.Replace(tmp, store, null);
        else File.Move(tmp, store);
    }

    void Sum()
    {
        double total = 0, today;
        foreach (var v in days.Values) total += v;
        days.TryGetValue(DateTime.Now.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), out today);
        Today = today;
        Total = total;
    }

    public static string Fmt(double sec)
    {
        long m = (long)(sec / 60);
        return m >= 60 ? m / 60 + "h " + (m % 60).ToString("00") + "m" : m + "m";
    }
}

class Dock : Form
{
    class Item { public IntPtr H, Hook; public N.RECT Orig; }

    const uint Z = N.SWP_NOMOVE | N.SWP_NOSIZE | N.SWP_NOACTIVATE;
    readonly List<Item> items = new List<Item>();
    readonly List<IntPtr> hooks = new List<IntPtr>();
    readonly N.WinEventProc proc; // field keeps the delegate alive while the native hook holds it
    readonly Overlay overlay = new Overlay();
    readonly Timer dragTimer = new Timer { Interval = 30 };
    readonly ITaskbarList taskbar = (ITaskbarList)new TaskbarList();
    readonly AgentTime agent = new AgentTime();
    readonly Timer agentTimer = new Timer { Interval = 60000 };
    int polling;
    IntPtr dragging;
    int pending;
    DateTime pendingUntil;
    bool wasMinimized;
    int hot = -1;
    Rectangle restore;
    string hole;

    Dock()
    {
        Text = "Bash Dock";
        FormBorderStyle = FormBorderStyle.None;
        Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
        BackColor = Color.FromArgb(24, 24, 24);
        ForeColor = Color.Gray;
        Size = new Size(1600, 1000);
        StartPosition = FormStartPosition.CenterScreen;
        DoubleBuffered = true;
        taskbar.HrInit();
        proc = OnEvent;
        foreach (uint ev in new[] { N.EVENT_SYSTEM_FOREGROUND, N.EVENT_SYSTEM_MOVESIZESTART, N.EVENT_SYSTEM_MOVESIZEEND, N.EVENT_OBJECT_DESTROY, N.EVENT_OBJECT_SHOW })
            hooks.Add(N.SetWinEventHook(ev, ev, IntPtr.Zero, proc, 0, 0, N.WINEVENT_OUTOFCONTEXT | N.WINEVENT_SKIPOWNPROCESS));
        Move += delegate { Tile(); };
        Resize += delegate { OnResized(); };
        Activated += delegate { Raise(Handle); };
        dragTimer.Tick += delegate { ShowPreview(); };
        agentTimer.Tick += delegate { Poll(); };
        agentTimer.Start();
    }

    void Poll()
    {
        if (System.Threading.Interlocked.Exchange(ref polling, 1) == 1) return;
        var pids = new HashSet<uint>();
        foreach (var it in items)
        {
            uint pid;
            N.GetWindowThreadProcessId(it.H, out pid);
            pids.Add(pid);
        }
        System.Threading.ThreadPool.QueueUserWorkItem(delegate
        {
            try { agent.Update(pids); } catch (Exception) { } // a locked or vanished transcript just waits for the next poll
            polling = 0;
            try { BeginInvoke((Action)delegate { Invalidate(new Rectangle(0, 0, ClientSize.Width, BarH)); }); } catch (Exception) { }
        });
    }

    int Px(int dip) { return (int)(dip * N.GetDpiForWindow(Handle) / 96); }

    int BarH { get { return Px(36); } }

    // + Git Bash, minimize, maximize, close
    Rectangle[] Buttons
    {
        get
        {
            int y = Px(5), h = BarH - Px(10), w = Px(40), x = ClientSize.Width - Pad - w;
            return new[] { new Rectangle(Px(6), y, Px(110), h), new Rectangle(x - 2 * w, y, w, h), new Rectangle(x - w, y, w, h), new Rectangle(x, y, w, h) };
        }
    }

    int ButtonAt(Point pt)
    {
        var b = Buttons;
        for (int i = 0; i < b.Length; i++) if (b[i].Contains(pt)) return i;
        return -1;
    }

    protected override CreateParams CreateParams
    {
        get
        {
            var cp = base.CreateParams;
            // WS_MINIMIZEBOX | WS_SYSMENU keep taskbar minimize/restore, WS_THICKFRAME lets the drawn frame resize;
            // no WS_MAXIMIZEBOX so snapping to the top never maximizes past ToggleMax
            cp.Style = (cp.Style | 0x20000 | 0x80000 | 0x40000) & ~0x10000;
            return cp;
        }
    }

    void ToggleMax()
    {
        if (restore.IsEmpty) { restore = Bounds; Bounds = Screen.FromHandle(Handle).WorkingArea; }
        else { Bounds = restore; restore = Rectangle.Empty; }
    }

    // a cut-out window shape instead of a transparency key: the layered title bar sometimes let clicks fall through
    void UpdateHole()
    {
        string key = items.Count > 0 ? ClientSize + "/" + N.GetDpiForWindow(Handle) : "";
        if (key == hole) return;
        hole = key;
        var old = Region;
        if (items.Count == 0) Region = null;
        else
        {
            var r = new Region(ClientRectangle);
            r.Exclude(Inner);
            Region = r;
        }
        if (old != null) old.Dispose();
    }

    int Pad { get { return Px(6); } }

    Rectangle Inner { get { return new Rectangle(Pad, BarH, Math.Max(0, ClientSize.Width - 2 * Pad), Math.Max(0, ClientSize.Height - BarH - Pad)); } }

    Rectangle Area { get { return RectangleToScreen(Inner); } }

    void Launch()
    {
        try { System.Diagnostics.Process.Start(@"C:\Program Files\Git\git-bash.exe", "--cd-to-home"); }
        catch (Exception ex) { MessageBox.Show(this, ex.Message, Text); return; }
        pending++;
        pendingUntil = DateTime.Now.AddSeconds(15);
    }

    static Rectangle[] Grid(Rectangle a, int n)
    {
        var r = new Rectangle[n];
        if (n == 0) return r;
        int cols = (int)Math.Ceiling(Math.Sqrt(n)), rows = (n + cols - 1) / cols;
        for (int i = 0; i < n; i++)
        {
            int row = i / cols, col = i % cols, inRow = row == rows - 1 ? n - cols * (rows - 1) : cols;
            r[i] = Rectangle.FromLTRB(
                a.X + a.Width * col / inRow, a.Y + a.Height * row / rows,
                a.X + a.Width * (col + 1) / inRow, a.Y + a.Height * (row + 1) / rows);
        }
        return r;
    }

    int CellAt(Point pt, int n)
    {
        var cells = Grid(Area, n);
        for (int i = 0; i < n; i++) if (cells[i].Contains(pt)) return i;
        return n - 1;
    }

    // watches the window's own moves: mintty rescales itself after landing on a monitor with another DPI
    Item Track(IntPtr h)
    {
        var it = new Item { H = h };
        N.GetWindowRect(h, out it.Orig);
        uint pid;
        N.GetWindowThreadProcessId(h, out pid);
        it.Hook = N.SetWinEventHook(N.EVENT_OBJECT_LOCATIONCHANGE, N.EVENT_OBJECT_LOCATIONCHANGE, IntPtr.Zero, proc, pid, 0, N.WINEVENT_OUTOFCONTEXT);
        taskbar.DeleteTab(h);
        BeginInvoke((Action)Poll); // after the caller adds it: its transcripts start counting from here
        return it;
    }

    void Untrack(int idx, bool showTab)
    {
        Poll();
        N.UnhookWinEvent(items[idx].Hook);
        if (showTab) taskbar.AddTab(items[idx].H);
        items.RemoveAt(idx);
    }

    int IndexOf(IntPtr h)
    {
        for (int i = 0; i < items.Count; i++) if (items[i].H == h) return i;
        return -1;
    }

    void Tile()
    {
        UpdateHole();
        if (WindowState == FormWindowState.Minimized) return;
        var cells = Grid(Area, items.Count);
        for (int i = 0; i < items.Count; i++) Place(items[i].H, cells[i], 0);
    }

    static void Place(IntPtr h, Rectangle c, int slack)
    {
        if (N.IsIconic(h) || N.IsZoomed(h)) N.ShowWindow(h, N.SW_RESTORE);
        N.RECT w, f;
        N.GetWindowRect(h, out w);
        // Win10+ windows have an invisible resize border; offset by it so the visible frames touch
        if (N.DwmGetWindowAttribute(h, N.DWMWA_EXTENDED_FRAME_BOUNDS, out f, Marshal.SizeOf(typeof(N.RECT))) != 0) f = w;
        if (Math.Abs(f.L - c.Left) <= slack && Math.Abs(f.T - c.Top) <= slack && Math.Abs(f.R - c.Right) <= slack && Math.Abs(f.B - c.Bottom) <= slack) return;
        N.SetWindowPos(h, IntPtr.Zero, c.X - (f.L - w.L), c.Y - (f.T - w.T),
            c.Width + (f.L - w.L) + (w.R - f.R), c.Height + (f.T - w.T) + (w.B - f.B),
            N.SWP_NOZORDER | N.SWP_NOACTIVATE);
    }

    // stacks the windows right under 'top' so other apps never end up between them (HWND_TOP from another process did not stick)
    void Raise(IntPtr top)
    {
        IntPtr after = top;
        foreach (var it in items)
        {
            if (it.H == top) continue;
            N.SetWindowPos(it.H, after, 0, 0, 0, 0, Z);
            after = it.H;
        }
        if (top != Handle) N.SetWindowPos(Handle, after, 0, 0, 0, 0, Z);
    }

    void ShowPreview()
    {
        N.POINT p;
        N.GetCursorPos(out p);
        var pt = new Point(p.X, p.Y);
        if (WindowState == FormWindowState.Minimized || !Area.Contains(pt)) { N.ShowWindow(overlay.Handle, N.SW_HIDE); return; }
        int n = items.Count + (IndexOf(dragging) >= 0 ? 0 : 1);
        var c = Grid(Area, n)[CellAt(pt, n)];
        N.SetWindowPos(overlay.Handle, N.HWND_TOPMOST, c.X, c.Y, c.Width, c.Height, N.SWP_NOACTIVATE | N.SWP_SHOWWINDOW);
    }

    void OnResized()
    {
        if (WindowState == FormWindowState.Minimized)
        {
            if (!wasMinimized) foreach (var it in items) N.ShowWindow(it.H, N.SW_SHOWMINNOACTIVE);
            wasMinimized = true;
            return;
        }
        if (wasMinimized) foreach (var it in items) N.ShowWindow(it.H, N.SW_SHOWNOACTIVATE);
        wasMinimized = false;
        Tile();
        Invalidate();
    }

    void OnEvent(IntPtr hook, uint ev, IntPtr h, int obj, int child, uint thread, uint time)
    {
        if (obj != 0 || child != 0) return;
        int idx = IndexOf(h);
        if (ev == N.EVENT_OBJECT_LOCATIONCHANGE)
        {
            // slack keeps a window that insists on its own size from bouncing back and forth with the dock
            if (idx >= 0 && h != dragging && WindowState != FormWindowState.Minimized && !N.IsIconic(h))
                Place(h, Grid(Area, items.Count)[idx], Px(24));
            return;
        }
        if (ev == N.EVENT_OBJECT_DESTROY)
        {
            if (idx >= 0) { Untrack(idx, false); Tile(); Invalidate(); }
            return;
        }
        if (ev == N.EVENT_SYSTEM_FOREGROUND)
        {
            if (idx >= 0) Raise(h);
            return;
        }
        if (ev == N.EVENT_OBJECT_SHOW)
        {
            if (idx < 0 && pending > 0 && DateTime.Now < pendingUntil && N.IsMintty(h))
            {
                pending--;
                items.Add(Track(h));
                Tile();
                Invalidate();
                Raise(Handle);
            }
            return;
        }
        if (!N.IsMintty(h)) return;
        if (ev == N.EVENT_SYSTEM_MOVESIZESTART)
        {
            dragging = h;
            dragTimer.Start();
            return;
        }
        dragTimer.Stop();
        dragging = IntPtr.Zero;
        N.ShowWindow(overlay.Handle, N.SW_HIDE);
        N.POINT p;
        N.GetCursorPos(out p);
        var pt = new Point(p.X, p.Y);
        bool inside = WindowState != FormWindowState.Minimized && Area.Contains(pt);
        if (idx >= 0)
        {
            if (inside)
            {
                var it = items[idx];
                items.RemoveAt(idx);
                items.Insert(CellAt(pt, items.Count + 1), it);
            }
            else Untrack(idx, true);
        }
        else if (inside) items.Insert(CellAt(pt, items.Count + 1), Track(h));
        else return;
        Tile();
        Invalidate();
        if (inside) Raise(h);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        using (var frame = new SolidBrush(Color.FromArgb(48, 48, 54)))
        using (var r = new Region(ClientRectangle))
        {
            r.Exclude(Inner);
            e.Graphics.FillRegion(frame, r);
        }
        var b = Buttons;
        for (int i = 0; i < b.Length; i++)
        {
            if (i != hot && i != 0) continue;
            var c = i != hot ? Color.FromArgb(58, 58, 58) : i == 3 ? Color.FromArgb(196, 43, 28) : Color.FromArgb(78, 78, 78);
            using (var br = new SolidBrush(c)) e.Graphics.FillRectangle(br, b[i]);
        }
        using (var font = new Font("Segoe UI", Px(13), GraphicsUnit.Pixel))
        {
            TextRenderer.DrawText(e.Graphics, "+  Git Bash", font, b[0], Color.White,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
            string at = "Agent Time   Today " + AgentTime.Fmt(agent.Today) + "   Total " + AgentTime.Fmt(agent.Total);
            int aw = TextRenderer.MeasureText(e.Graphics, at, font).Width, ax = b[1].Left - Px(12) - aw;
            TextRenderer.DrawText(e.Graphics, at, font, Rectangle.FromLTRB(ax, b[0].Top, b[1].Left - Px(12), b[0].Bottom),
                Color.FromArgb(255, 210, 63), TextFormatFlags.VerticalCenter);
            TextRenderer.DrawText(e.Graphics, Text, font, Rectangle.FromLTRB(b[0].Right + Px(12), b[0].Top, ax - Px(12), b[0].Bottom),
                Color.FromArgb(190, 190, 190), TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
        }
        using (var pen = new Pen(Color.White, Math.Max(1, Px(1))))
        {
            int s = Px(5);
            Point m1 = Mid(b[1]), m2 = Mid(b[2]), m3 = Mid(b[3]);
            e.Graphics.DrawLine(pen, m1.X - s, m1.Y, m1.X + s, m1.Y);
            e.Graphics.DrawRectangle(pen, m2.X - s, m2.Y - s, 2 * s, 2 * s);
            e.Graphics.DrawLine(pen, m3.X - s, m3.Y - s, m3.X + s, m3.Y + s);
            e.Graphics.DrawLine(pen, m3.X - s, m3.Y + s, m3.X + s, m3.Y - s);
        }
        if (items.Count > 0) return;
        var fmt = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
        e.Graphics.DrawString("Git Bash 창의 제목 표시줄을 잡아 여기에 끌어다 놓거나, 위의 + Git Bash를 누르세요", Font, Brushes.Gray,
            Inner, fmt);
    }

    static Point Mid(Rectangle r) { return new Point(r.X + r.Width / 2, r.Y + r.Height / 2); }

    void SetHot(int i)
    {
        if (i == hot) return;
        hot = i;
        Invalidate(new Rectangle(0, 0, ClientSize.Width, BarH));
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        SetHot(ButtonAt(e.Location));
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        base.OnMouseLeave(e);
        SetHot(-1);
    }

    protected override void OnMouseClick(MouseEventArgs e)
    {
        base.OnMouseClick(e);
        if (e.Button != MouseButtons.Left) return;
        switch (ButtonAt(e.Location))
        {
            case 0: Launch(); break;
            case 1: WindowState = FormWindowState.Minimized; break;
            case 2: ToggleMax(); break;
            case 3: Close(); break;
        }
    }

    // the window has no system frame: the drawn top bar is the caption and the drawn frame resizes
    protected override void WndProc(ref Message m)
    {
        if (m.Msg == 0xA3 && m.WParam.ToInt32() == 2) { ToggleMax(); return; } // WM_NCLBUTTONDBLCLK on the caption
        if (m.Msg == 0x83 && m.WParam != IntPtr.Zero) { m.Result = IntPtr.Zero; return; } // WM_NCCALCSIZE: no system frame
        // the old-style caption Windows paints on activation would cover the drawn bar
        if (m.Msg == 0x85) { m.Result = IntPtr.Zero; return; } // WM_NCPAINT
        if (m.Msg == 0x86) m.LParam = new IntPtr(-1); // WM_NCACTIVATE: -1 skips the frame repaint
        base.WndProc(ref m);
        if (m.Msg == 0x02E0) { Tile(); Invalidate(); return; } // WM_DPICHANGED: the bar and frame sizes follow the new DPI
        if (m.Msg != 0x84) return; // WM_NCHITTEST
        long lp = m.LParam.ToInt64();
        var pt = PointToClient(new Point((short)(lp & 0xFFFF), (short)((lp >> 16) & 0xFFFF)));
        int g = Pad, hit = 0;
        if (restore.IsEmpty)
        {
            bool left = pt.X < g, right = pt.X >= ClientSize.Width - g, top = pt.Y < g, bottom = pt.Y >= ClientSize.Height - g;
            hit = top ? (left ? 13 : right ? 14 : 12) : bottom ? (left ? 16 : right ? 17 : 15) : left ? 10 : right ? 11 : 0;
        }
        if (hit == 0 && pt.Y < BarH && ButtonAt(pt) < 0) hit = 2; // HTCAPTION
        if (hit != 0) m.Result = new IntPtr(hit);
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        foreach (var hk in hooks) N.UnhookWinEvent(hk);
        foreach (var it in items)
        {
            if (!N.IsWindow(it.H)) continue;
            if (N.IsIconic(it.H) || N.IsZoomed(it.H)) N.ShowWindow(it.H, N.SW_RESTORE);
            N.SetWindowPos(it.H, IntPtr.Zero, it.Orig.L, it.Orig.T, it.Orig.R - it.Orig.L, it.Orig.B - it.Orig.T,
                N.SWP_NOZORDER | N.SWP_NOACTIVATE);
            taskbar.AddTab(it.H);
            N.UnhookWinEvent(it.Hook);
        }
        base.OnFormClosing(e);
    }

    class Overlay : Form
    {
        public Overlay()
        {
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.Manual;
            BackColor = Color.DodgerBlue;
            Opacity = 0.35;
        }

        protected override bool ShowWithoutActivation { get { return true; } }

        protected override CreateParams CreateParams
        {
            get
            {
                var cp = base.CreateParams;
                cp.ExStyle |= 0x20 | 0x80 | 0x08000000; // click-through, no taskbar button, never takes focus
                return cp;
            }
        }
    }

    static void Check(bool ok, string what) { if (!ok) throw new Exception("selftest failed: " + what); }

    static int SelfTest()
    {
        var a = new Rectangle(0, 0, 1500, 1000);
        var c = Grid(a, 5);
        Check(c[0] == Rectangle.FromLTRB(0, 0, 500, 500) && c[2].Right == 1500, "5 windows: 3 on top");
        Check(c[3] == Rectangle.FromLTRB(0, 500, 750, 1000) && c[4] == Rectangle.FromLTRB(750, 500, 1500, 1000), "5 windows: 2 below");
        Check(Grid(a, 1)[0] == a, "1 window fills the dock");
        for (int n = 1; n <= 12; n++)
        {
            var cells = Grid(a, n);
            long sum = 0;
            for (int i = 0; i < n; i++)
            {
                sum += (long)cells[i].Width * cells[i].Height;
                for (int j = i + 1; j < n; j++) Check(!cells[i].IntersectsWith(cells[j]), "no overlap, n=" + n);
            }
            Check(sum == (long)a.Width * a.Height, "cells cover the dock, n=" + n);
        }
        var hk = N.SetWinEventHook(N.EVENT_SYSTEM_MOVESIZEEND, N.EVENT_SYSTEM_MOVESIZEEND, IntPtr.Zero,
            delegate { }, 0, 0, N.WINEVENT_OUTOFCONTEXT);
        Check(hk != IntPtr.Zero, "event hook installs");
        N.UnhookWinEvent(hk);
        var t0 = new DateTime(2026, 1, 1, 12, 0, 0, DateTimeKind.Local).ToUniversalTime();
        var log = new AgentTime.Log();
        double worked = 0;
        object[] seq = { "user", 0, "tool_use", 60, "user", 120, "end_turn", 180, "user", 7200, "end_turn", 7230,
            "user", 8000, "tool_use", 8010, "user", 9210, "end_turn", 9215 };
        for (int i = 0; i < seq.Length; i += 2)
        {
            string kind = (string)seq[i], ts = t0.AddSeconds((int)seq[i + 1]).ToString("yyyy-MM-ddTHH:mm:ss.fffZ", CultureInfo.InvariantCulture);
            string line = kind == "user" ? "{\"type\":\"user\",\"timestamp\":\"" + ts + "\"}"
                : "{\"type\":\"assistant\",\"timestamp\":\"" + ts + "\",\"message\":{\"stop_reason\":\"" + kind + "\"}}";
            AgentTime.Feed(log, line, delegate(DateTime x, DateTime y) { worked += (y - x).TotalSeconds; });
        }
        Check(worked == 225, "agent time: work turns counted, idle and 20-minute gaps skipped (" + worked + ")");
        var days = new SortedDictionary<string, double>();
        AgentTime.Add(days, new DateTime(2026, 1, 1, 23, 50, 0, DateTimeKind.Local).ToUniversalTime(),
            new DateTime(2026, 1, 2, 0, 10, 0, DateTimeKind.Local).ToUniversalTime());
        Check(days.Count == 2 && days["2026-01-01"] == 600 && days["2026-01-02"] == 600, "agent time: split at local midnight");
        return 0;
    }

    [STAThread]
    static int Main(string[] args)
    {
        try { N.SetProcessDpiAwarenessContext(new IntPtr(-4)); } catch (EntryPointNotFoundException) { }
        if (args.Length > 0 && args[0] == "--selftest")
        {
            try { return SelfTest(); } catch (Exception ex) { Console.Error.WriteLine(ex.Message); return 1; }
        }
        Application.EnableVisualStyles();
        Application.Run(new Dock());
        return 0;
    }
}
