// X23Tray — значок в трее для мыши EWEADN X23 Pro (донгл 2.4 ГГц 04F3:026F, провод 04F3:026E).
// Протокол взят из официальной веб-утилиты hub.eweadn.cn:
//   статус  — входной отчёт 4 на коллекции COL03 (запрашивается чтением feature-отчёта 5 на COL04);
//   команды — feature-отчёт 6 на COL04: [cmd, seq, 1, checksum, данные..., паддинг], подтверждение — feature 6, байт 1 == 1.
// Собирается встроенным компилятором .NET Framework (C# 5), см. build.cmd.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;
using Microsoft.Win32.SafeHandles;

namespace X23Tray
{
    static class Native
    {
        public static readonly Guid HidGuid = new Guid("4d1e55b2-f16f-11cf-88cb-001111000030");

        [StructLayout(LayoutKind.Sequential)]
        public struct SP_DEVICE_INTERFACE_DATA { public int cbSize; public Guid InterfaceClassGuid; public int Flags; public IntPtr Reserved; }

        [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        public static extern IntPtr SetupDiGetClassDevs(ref Guid g, IntPtr enumerator, IntPtr parent, int flags);
        [DllImport("setupapi.dll", SetLastError = true)]
        public static extern bool SetupDiEnumDeviceInterfaces(IntPtr set, IntPtr devInfo, ref Guid g, int index, ref SP_DEVICE_INTERFACE_DATA data);
        [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        public static extern bool SetupDiGetDeviceInterfaceDetail(IntPtr set, ref SP_DEVICE_INTERFACE_DATA data, IntPtr detail, int size, out int required, IntPtr devInfo);
        [DllImport("setupapi.dll")]
        public static extern bool SetupDiDestroyDeviceInfoList(IntPtr set);

        [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        public static extern SafeFileHandle CreateFile(string name, uint access, uint share, IntPtr sa, uint creation, uint flags, IntPtr template);
        [DllImport("hid.dll", SetLastError = true)]
        public static extern bool HidD_GetFeature(SafeFileHandle h, byte[] buf, int len);
        [DllImport("hid.dll", SetLastError = true)]
        public static extern bool HidD_SetFeature(SafeFileHandle h, byte[] buf, int len);
        [DllImport("user32.dll")]
        public static extern bool DestroyIcon(IntPtr h);

        public static List<string> HidPaths()
        {
            var list = new List<string>();
            Guid g = HidGuid;
            IntPtr set = SetupDiGetClassDevs(ref g, IntPtr.Zero, IntPtr.Zero, 0x12); // PRESENT | DEVICEINTERFACE
            if (set == new IntPtr(-1)) return list;
            try
            {
                var data = new SP_DEVICE_INTERFACE_DATA();
                data.cbSize = Marshal.SizeOf(data);
                for (int i = 0; SetupDiEnumDeviceInterfaces(set, IntPtr.Zero, ref g, i, ref data); i++)
                {
                    int req;
                    SetupDiGetDeviceInterfaceDetail(set, ref data, IntPtr.Zero, 0, out req, IntPtr.Zero);
                    IntPtr buf = Marshal.AllocHGlobal(req);
                    try
                    {
                        Marshal.WriteInt32(buf, IntPtr.Size == 8 ? 8 : 6);
                        if (SetupDiGetDeviceInterfaceDetail(set, ref data, buf, req, out req, IntPtr.Zero))
                            list.Add(Marshal.PtrToStringUni(new IntPtr(buf.ToInt64() + 4)));
                    }
                    finally { Marshal.FreeHGlobal(buf); }
                }
            }
            finally { SetupDiDestroyDeviceInfoList(set); }
            return list;
        }
    }

    class MouseStatus
    {
        public int LinkStatus, Level, ReportRate, Battery, BatteryStatus, MaxReportRate, SensorType;
        public bool Wired;
        public DateTime When;
    }

    // Работа с устройством. Все команды идут под замком; чтение статуса — в своём потоке.
    class Mouse : IDisposable
    {
        const int ReportLen = 32; // байт с ID отчёта, по HID-описанию донгла
        SafeFileHandle input, feature;
        FileStream inputStream;
        Thread reader;
        readonly object cmdLock = new object();
        int seq = 1;
        volatile bool disposed;

        public bool Wired { get; private set; }
        public event Action<MouseStatus> StatusReceived;
        public event Action Lost;

        public static Mouse Open()
        {
            string col3 = null, col4 = null; bool wired = false;
            foreach (string p in Native.HidPaths())
            {
                string l = p.ToLowerInvariant();
                bool dongle = l.Contains("vid_04f3&pid_026f"), cable = l.Contains("vid_04f3&pid_026e");
                if (!(dongle || cable) || !l.Contains("&mi_01")) continue;
                if (l.Contains("&col03")) { col3 = p; wired = cable; }
                else if (l.Contains("&col04")) col4 = p;
            }
            if (col3 == null || col4 == null) return null;
            var m = new Mouse();
            m.Wired = wired;
            m.input = Native.CreateFile(col3, 0xC0000000, 3, IntPtr.Zero, 3, 0x40000000, IntPtr.Zero);
            m.feature = Native.CreateFile(col4, 0xC0000000, 3, IntPtr.Zero, 3, 0, IntPtr.Zero);
            if (m.input.IsInvalid || m.feature.IsInvalid) { m.Dispose(); return null; }
            m.inputStream = new FileStream(m.input, FileAccess.ReadWrite, ReportLen + 1, true);
            m.reader = new Thread(m.ReadLoop) { IsBackground = true, Name = "X23 reader" };
            m.reader.Start();
            return m;
        }

        void ReadLoop()
        {
            var buf = new byte[ReportLen + 1];
            try
            {
                while (!disposed)
                {
                    int n = inputStream.Read(buf, 0, buf.Length);
                    if (n <= 0) break;
                    if (buf[0] == 4 && n >= 10)
                    {
                        var s = new MouseStatus
                        {
                            LinkStatus = buf[1], Level = buf[2], ReportRate = buf[3], Battery = buf[4],
                            BatteryStatus = buf[5], MaxReportRate = buf[8], SensorType = buf[9],
                            Wired = Wired, When = DateTime.Now
                        };
                        var h = StatusReceived; if (h != null) h(s);
                    }
                }
            }
            catch (Exception) { }
            if (!disposed) { var h = Lost; if (h != null) h(); }
        }

        // Просит мышь прислать статус (входной отчёт 4).
        public bool RequestStatus()
        {
            lock (cmdLock)
            {
                var f = new byte[ReportLen + 1]; f[0] = 5;
                return Native.HidD_GetFeature(feature, f, f.Length);
            }
        }

        // Собирает и отправляет команду так же, как веб-утилита: 31 байт + контрольная сумма на позиции 3.
        // Последний байт после вставки суммы — паддинг, он не влезает в 32-байтовый отчёт и отбрасывается.
        public bool Send(byte cmd, byte[] payload, byte pad) { return SendWithAxis(cmd, 1, payload, pad); }

        // Третий байт почти у всех команд равен 1; у команды DPI это ось: 2 — X, 18 — Y.
        public bool SendWithAxis(byte cmd, byte third, byte[] payload, byte pad)
        {
            lock (cmdLock)
            {
                var b = new List<byte>();
                b.Add(cmd); b.Add((byte)seq); b.Add(third);
                seq = (seq + 1) % 256;
                b.AddRange(payload);
                while (b.Count < 31) b.Add(pad);
                int sum = 6;
                for (int i = 0; i < b.Count; i++) if (i != 3) sum += b[i];
                b.Insert(3, (byte)(sum & 255));

                var report = new byte[ReportLen];
                report[0] = 6;
                for (int i = 0; i < ReportLen - 1; i++) report[i + 1] = b[i];

                for (int attempt = 0; attempt < 3; attempt++)
                {
                    Thread.Sleep(100 + attempt * 50);
                    Native.HidD_SetFeature(feature, report, report.Length);
                    Thread.Sleep(60);
                    var ack = new byte[ReportLen + 1]; ack[0] = 6;
                    if (Native.HidD_GetFeature(feature, ack, ack.Length) && ack[1] == 1) return true;
                }
                return false;
            }
        }

        public void Dispose()
        {
            disposed = true;
            try { if (inputStream != null) inputStream.Dispose(); } catch { }
            try { if (input != null) input.Dispose(); } catch { }
            try { if (feature != null) feature.Dispose(); } catch { }
        }
    }

    // Таблица DPI: мышь сообщает только номер ступени, поэтому значения хранятся здесь.
    class Settings
    {
        public int[] Dpi = { 800, 1600, 2400, 3200, 6400, 12000 };
        public int LowBattery = 15;

        static string Dir { get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "X23Tray"); } }
        public static string FilePath { get { return Path.Combine(Dir, "settings.ini"); } }

        public static Settings Load()
        {
            var s = new Settings();
            try
            {
                if (!File.Exists(FilePath)) { s.Save(); return s; }
                foreach (string raw in File.ReadAllLines(FilePath))
                {
                    string line = raw.Trim();
                    if (line.StartsWith("#") || !line.Contains("=")) continue;
                    string k = line.Substring(0, line.IndexOf('=')).Trim().ToLowerInvariant();
                    string v = line.Substring(line.IndexOf('=') + 1).Trim();
                    int d;
                    if (k == "dpi")
                    {
                        var vals = new List<int>();
                        foreach (string part in v.Split(',', ' ', ';')) if (int.TryParse(part, out d) && d >= 100) vals.Add(d);
                        if (vals.Count >= 1 && vals.Count <= 8) s.Dpi = vals.ToArray();
                    }
                    else if (k == "lowbattery" && int.TryParse(v, out d) && d >= 0 && d <= 100) s.LowBattery = d;
                }
            }
            catch { }
            return s;
        }

        public void Save()
        {
            try
            {
                Directory.CreateDirectory(Dir);
                File.WriteAllText(FilePath,
                    "# Ступени DPI (1–8 значений, шаг 100). Мышь сообщает только номер ступени, поэтому значения хранятся здесь\n" +
                    "# и целиком отправляются в мышь при выборе ступени из меню. Должны совпадать с выставленными в веб-настройке.\n" +
                    "dpi=" + string.Join(",", Array.ConvertAll(Dpi, x => x.ToString())) + "\n" +
                    "# Предупреждать, когда заряд ниже, %\n" +
                    "lowbattery=" + LowBattery + "\n", new UTF8Encoding(false));
            }
            catch { }
        }
    }

    class TrayApp : ApplicationContext
    {
        readonly NotifyIcon tray = new NotifyIcon();
        readonly Control ui = new Control();
        readonly System.Windows.Forms.Timer poll = new System.Windows.Forms.Timer();
        Settings settings = Settings.Load();
        Mouse mouse;
        MouseStatus status;
        bool lowWarned;
        IntPtr iconHandle = IntPtr.Zero;

        static readonly int[] RateHz = { 125, 250, 500, 1000, 2000, 4000, 8000 };
        static readonly byte[] RateCode = { 8, 4, 2, 1, 17, 18, 20 };

        public TrayApp()
        {
            ui.CreateControl();
            tray.Visible = true;
            tray.ContextMenuStrip = new ContextMenuStrip();
            tray.ContextMenuStrip.Opening += (s, e) => BuildMenu();
            tray.MouseClick += (s, e) => { if (e.Button == MouseButtons.Left) Refresh(); };
            poll.Interval = 30000;
            poll.Tick += (s, e) => Refresh();
            poll.Start();
            Redraw();
            Refresh();
        }

        void Refresh()
        {
            if (mouse == null) Connect();
            if (mouse != null && !mouse.RequestStatus()) Disconnect();
            Redraw();
        }

        void Connect()
        {
            mouse = Mouse.Open();
            if (mouse == null) return;
            mouse.StatusReceived += s => ui.BeginInvoke(new Action(() => OnStatus(s)));
            mouse.Lost += () => ui.BeginInvoke(new Action(() => { Disconnect(); Redraw(); }));
        }

        void Disconnect()
        {
            if (mouse != null) { mouse.Dispose(); mouse = null; }
            status = null;
        }

        void OnStatus(MouseStatus s)
        {
            status = s;
            if (s.LinkStatus != 0 && s.BatteryStatus == 0 && s.Battery <= settings.LowBattery)
            {
                if (!lowWarned)
                {
                    lowWarned = true;
                    tray.ShowBalloonTip(5000, "X23 Pro", "Заряд мыши: " + s.Battery + "%. Пора поставить на зарядку.", ToolTipIcon.Warning);
                }
            }
            else if (s.Battery > settings.LowBattery + 5 || s.BatteryStatus != 0) lowWarned = false;
            Redraw();
        }

        bool Online { get { return mouse != null && status != null && status.LinkStatus != 0; } }
        int DpiStep { get { return status != null && status.SensorType != 17 ? 50 : 100; } }

        string RateText(int code)
        {
            int i = Array.IndexOf(RateCode, (byte)code);
            return i >= 0 ? RateHz[i] + " Гц" : "код " + code;
        }

        string BatteryText()
        {
            if (status.BatteryStatus == 1) return "заряжается";
            if (status.BatteryStatus == 2) return "заряжена, 100%";
            return status.Battery + "%";
        }

        string CurrentDpiText()
        {
            int lvl = status.Level;
            string val = lvl >= 0 && lvl < settings.Dpi.Length ? settings.Dpi[lvl] + " DPI" : "DPI";
            return val + " (ступень " + (lvl + 1) + ")";
        }

        void Redraw()
        {
            string tip;
            if (mouse == null) tip = "X23 Pro: донгл не найден";
            else if (status == null) tip = "X23 Pro: жду ответа мыши";
            else if (status.LinkStatus == 0) tip = "X23 Pro: мышь не на связи (спит или выключена)";
            else tip = "X23 Pro: заряд " + BatteryText() + "\n" + CurrentDpiText() + " · " + RateText(status.ReportRate);
            tray.Text = tip.Length > 127 ? tip.Substring(0, 127) : tip;
            SetIcon();
        }

        // Значок: заряд числом; фон заполняется снизу пропорционально заряду, цвет — по уровню.
        void SetIcon()
        {
            Size sz = SystemInformation.SmallIconSize;
            int w = Math.Max(16, sz.Width), h = Math.Max(16, sz.Height);
            using (var bmp = new Bitmap(w, h))
            using (var g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.Clear(Color.Transparent);
                Color fill; string text; float level;
                if (mouse == null || status == null || status.LinkStatus == 0) { fill = Color.FromArgb(130, 130, 130); text = "–"; level = 1f; }
                else if (status.BatteryStatus == 1) { fill = Color.FromArgb(30, 120, 220); text = "⚡"; level = 1f; }
                else
                {
                    int b = status.BatteryStatus == 2 ? 100 : Math.Max(0, Math.Min(100, status.Battery));
                    fill = b <= settings.LowBattery ? Color.FromArgb(215, 45, 35) : b <= 40 ? Color.FromArgb(225, 145, 15) : Color.FromArgb(35, 150, 65);
                    text = b.ToString();
                    level = Math.Max(0.12f, b / 100f);
                }
                Draw(g, w, h, fill, text, level);
                IntPtr hIcon = bmp.GetHicon();
                var old = tray.Icon;
                tray.Icon = Icon.FromHandle(hIcon);
                if (old != null) old.Dispose();
                if (iconHandle != IntPtr.Zero) Native.DestroyIcon(iconHandle);
                iconHandle = hIcon;
            }
        }

        public static void Draw(Graphics g, int w, int h, Color fill, string text, float level)
        {
            var rect = new RectangleF(0.5f, 0.5f, w - 1, h - 1);
            using (var path = RoundRect(rect, w / 5f))
            {
                using (var track = new SolidBrush(Color.FromArgb(235, 45, 45, 45))) g.FillPath(track, path);
                var clip = g.Clip;
                g.SetClip(path);
                float top = rect.Bottom - rect.Height * level;
                using (var br = new SolidBrush(fill)) g.FillRectangle(br, rect.X, top, rect.Width, rect.Bottom - top);
                g.Clip = clip;
            }
            using (var tp = new GraphicsPath())
            using (var fam = new FontFamily("Segoe UI"))
            using (var sf = StringFormat.GenericTypographic)
            {
                // Рисуем крупно, затем вписываем: высота цифр — 70% значка, по ширине сжимаем, если не влезает («100»).
                tp.AddString(text, fam, (int)FontStyle.Bold, 100f, new PointF(0, 0), sf);
                RectangleF tb = tp.GetBounds();
                float sy = h * 0.70f / tb.Height;
                float sx = Math.Min(sy, (w - 1.5f) / tb.Width);
                if (!char.IsDigit(text[0])) sy = sx = Math.Min(h * 0.70f / tb.Height, w * 0.55f / tb.Width); // знаки — без растяжения
                using (var m = new Matrix())
                {
                    m.Translate(w / 2f, h / 2f);
                    m.Scale(sx, sy);
                    m.Translate(-(tb.X + tb.Width / 2f), -(tb.Y + tb.Height / 2f));
                    tp.Transform(m);
                }
                using (var pen = new Pen(Color.FromArgb(200, 0, 0, 0), Math.Max(1.5f, h / 10f)) { LineJoin = LineJoin.Round })
                    g.DrawPath(pen, tp);
                g.FillPath(Brushes.White, tp);
            }
        }

        static GraphicsPath RoundRect(RectangleF r, float rad)
        {
            var p = new GraphicsPath(); float d = rad * 2;
            p.AddArc(r.X, r.Y, d, d, 180, 90); p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90); p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            p.CloseFigure(); return p;
        }

        static ToolStripMenuItem Info(string t) { return new ToolStripMenuItem(t) { Enabled = false }; }

        static ToolStripMenuItem Item(string text, bool check, EventHandler click)
        {
            var it = new ToolStripMenuItem(text) { Checked = check };
            it.Click += click;
            return it;
        }

        void BuildMenu()
        {
            var m = tray.ContextMenuStrip; m.Items.Clear();
            var head = new ToolStripMenuItem("EWEADN X23 Pro") { Enabled = false };
            head.Font = new Font(head.Font, FontStyle.Bold);
            m.Items.Add(head);
            if (mouse == null) m.Items.Add(Info("Донгл не найден"));
            else if (status == null) m.Items.Add(Info("Жду ответа мыши…"));
            else if (!Online) m.Items.Add(Info("Мышь не на связи (спит или выключена)"));
            else
            {
                m.Items.Add(Info("Заряд: " + BatteryText()));
                m.Items.Add(Info("Подключение: " + (status.Wired ? "кабель" : "2.4 ГГц")));
                m.Items.Add(Info("Сейчас: " + CurrentDpiText()));
                m.Items.Add(Info("Опрос: " + RateText(status.ReportRate)));
                m.Items.Add(new ToolStripSeparator());
                m.Items.Add(DpiMenu());
                m.Items.Add(RateMenu());
            }
            m.Items.Add(new ToolStripSeparator());
            m.Items.Add(Item("Остальные настройки — веб-утилита EWEADN…", false, (s, e) => OpenWeb()));
            m.Items.Add(new ToolStripSeparator());
            m.Items.Add(Item("Обновить", false, (s, e) => Refresh()));
            m.Items.Add(Item("Запускать при входе в Windows", Autostart, (s, e) => Autostart = !Autostart));
            m.Items.Add(Item("Открыть файл настроек", false, (s, e) => OpenSettings()));
            m.Items.Add(Item("Выход", false, (s, e) => ExitThread()));
        }

        ToolStripMenuItem DpiMenu()
        {
            var dpi = new ToolStripMenuItem("Ступень DPI");
            for (int i = 0; i < settings.Dpi.Length; i++)
            {
                int idx = i;
                dpi.DropDownItems.Add(Item((i + 1) + ":  " + settings.Dpi[i] + " DPI", status.Level == i, (s, e) => SetDpiLevel(idx)));
            }
            dpi.DropDownItems.Add(new ToolStripSeparator());
            dpi.DropDownItems.Add(Item("Изменить таблицу DPI…", false, (s, e) => OpenSettings()));
            return dpi;
        }

        ToolStripMenuItem RateMenu()
        {
            var rate = new ToolStripMenuItem("Частота опроса");
            int maxIdx;
            switch (status.MaxReportRate) { case 8: maxIdx = 6; break; case 4: maxIdx = 5; break; case 2: maxIdx = 4; break; case 49: maxIdx = 1; break; default: maxIdx = 3; break; }
            for (int i = 0; i <= maxIdx; i++)
            {
                byte code = RateCode[i];
                rate.DropDownItems.Add(Item(RateHz[i] + " Гц", status.ReportRate == code,
                    (s, e) => Run("частота опроса " + RateText(code), () => mouse.Send(4, new byte[] { code }, 0), null)));
            }
            return rate;
        }

        // Выполняет команду в фоне; при успехе применяет изменение к настройкам и сохраняет их.
        void Run(string what, Func<bool> action, Action onSuccess)
        {
            if (mouse == null) return;
            ThreadPool.QueueUserWorkItem(_ =>
            {
                bool ok;
                try { ok = action(); } catch { ok = false; }
                ui.BeginInvoke(new Action(() =>
                {
                    if (ok && onSuccess != null) { onSuccess(); settings.Save(); }
                    if (!ok) tray.ShowBalloonTip(4000, "X23 Pro", "Мышь не подтвердила: " + what, ToolTipIcon.Error);
                    Refresh();
                }));
            });
        }

        // Ступень DPI задаётся вместе со всей таблицей, отдельно по X и по Y — как в веб-утилите.
        void SetDpiLevel(int level)
        {
            int[] table = settings.Dpi;
            int step = DpiStep, max = status.SensorType == 80 ? 30000 : status.SensorType == 149 ? 26000 : 12000;
            Run("DPI " + table[level], () =>
            {
                foreach (byte axis in new byte[] { 2, 18 })
                {
                    var p = new List<byte>();
                    p.Add((byte)level);
                    int mask = 0; for (int i = 0; i < table.Length && i < 8; i++) mask |= 1 << i;
                    p.Add((byte)mask);
                    for (int i = 0; i < 8; i++)
                    {
                        int v = i < table.Length ? Math.Max(step, Math.Min(max, table[i])) : 0;
                        int code = i < table.Length ? v / step - 1 : -1;
                        p.Add((byte)(code & 255)); p.Add((byte)((code >> 8) & 255));
                    }
                    if (!mouse.SendWithAxis(2, axis, p.ToArray(), 255)) return false;
                    Thread.Sleep(200);
                }
                return true;
            }, null);
        }

        // Официальная веб-утилита (Chrome или Edge): кнопки, подсветка, сон, датчик, LOD, макросы.
        const string WebUrl = "https://hub.eweadn.cn/ydx/web/index.html#/device?productId=623&vendorId=1267&productName=X23+Pro+Receiver";
        static void OpenWeb()
        {
            try { System.Diagnostics.Process.Start(WebUrl); } catch { }
        }

        void OpenSettings()
        {
            settings.Save();
            var p = System.Diagnostics.Process.Start("notepad.exe", "\"" + Settings.FilePath + "\"");
            if (p == null) return;
            p.EnableRaisingEvents = true;
            p.Exited += (s, e) => ui.BeginInvoke(new Action(() => { settings = Settings.Load(); Redraw(); }));
        }

        const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
        static bool Autostart
        {
            get { using (var k = Registry.CurrentUser.OpenSubKey(RunKey)) return k != null && k.GetValue("X23Tray") != null; }
            set
            {
                using (var k = Registry.CurrentUser.CreateSubKey(RunKey))
                {
                    if (value) k.SetValue("X23Tray", "\"" + Application.ExecutablePath + "\"");
                    else k.DeleteValue("X23Tray", false);
                }
            }
        }

        protected override void ExitThreadCore()
        {
            poll.Stop();
            Disconnect();
            tray.Visible = false;
            tray.Dispose();
            if (iconHandle != IntPtr.Zero) Native.DestroyIcon(iconHandle);
            base.ExitThreadCore();
        }
    }

    static class Program
    {
        [STAThread]
        static void Main(string[] args)
        {
            if (args.Length > 0 && args[0] == "--status") { PrintStatus(args); return; }
            if (args.Length > 1 && args[0] == "--render") { RenderSamples(args[1]); return; }
            bool created;
            using (var mtx = new Mutex(true, "X23Tray-single-instance", out created))
            {
                if (!created) return;
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                Application.Run(new TrayApp());
            }
        }

        static void RenderSamples(string dir)
        {
            var cases = new object[][] {
                new object[] { "100", Color.FromArgb(35, 150, 65), "100", 1f }, new object[] { "64", Color.FromArgb(35, 150, 65), "64", 0.64f },
                new object[] { "33", Color.FromArgb(225, 145, 15), "33", 0.33f }, new object[] { "9", Color.FromArgb(215, 45, 35), "9", 0.12f },
                new object[] { "chg", Color.FromArgb(30, 120, 220), "⚡", 1f }, new object[] { "off", Color.FromArgb(130, 130, 130), "–", 1f } };
            foreach (int size in new[] { 16, 20, 24, 32 })
                foreach (var c in cases)
                    using (var bmp = new Bitmap(size, size))
                    using (var g = Graphics.FromImage(bmp))
                    {
                        g.SmoothingMode = SmoothingMode.AntiAlias;
                        TrayApp.Draw(g, size, size, (Color)c[1], (string)c[2], (float)c[3]);
                        bmp.Save(Path.Combine(dir, size + "_" + c[0] + ".png"));
                    }
        }

        // Для проверки из консоли: X23Tray.exe --status > out.txt
        static void PrintStatus(string[] args)
        {
            var m = Mouse.Open();
            if (m == null) { Console.WriteLine("device not found"); return; }
            var done = new ManualResetEvent(false);
            m.StatusReceived += s =>
            {
                Console.WriteLine("link={0} level={1} rate={2} battery={3} batteryStatus={4} maxRate={5} sensor={6} wired={7}",
                    s.LinkStatus, s.Level, s.ReportRate, s.Battery, s.BatteryStatus, s.MaxReportRate, s.SensorType, s.Wired);
                done.Set();
            };
            Console.WriteLine("request=" + m.RequestStatus());
            if (!done.WaitOne(2000)) Console.WriteLine("no status report");
            if (args.Length > 2 && args[1] == "--rate")
            {
                done.Reset();
                Console.WriteLine("set rate code " + args[2] + " ack=" + m.Send(4, new byte[] { byte.Parse(args[2]) }, 0));
                m.RequestStatus();
                if (!done.WaitOne(2000)) Console.WriteLine("no status report");
            }
            m.Dispose();
        }
    }
}
