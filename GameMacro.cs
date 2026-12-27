using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

[assembly: System.Reflection.AssemblyVersion("1.4.0.0")]
[assembly: System.Reflection.AssemblyFileVersion("1.4.0.0")]
[assembly: System.Reflection.AssemblyInformationalVersion("1.4.0")]
[assembly: System.Reflection.AssemblyProduct("GameMacro")]

static class GameMacro
{
    [STAThread]
    static void Main()
    {
        bool first;
        using (var instance = new Mutex(true, @"Local\GameMacroDesktop", out first))
        {
            if (!first)
            {
                MessageBox.Show("GameMacro вече е отворена.", "GameMacro");
                return;
            }
            Native.SetProcessDPIAware();
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.Run(new SettingsWindow());
        }
    }
}

static class Native
{
    [DllImport("user32.dll")] internal static extern bool SetProcessDPIAware();
    [DllImport("user32.dll")] internal static extern short GetAsyncKeyState(int key);
    [DllImport("user32.dll")] internal static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] internal static extern uint GetWindowThreadProcessId(IntPtr window, out int processId);
    [DllImport("user32.dll")] internal static extern void mouse_event(uint flags, uint x, uint y, uint data, UIntPtr extra);
    [DllImport("user32.dll")] internal static extern void keybd_event(byte key, byte scan, uint flags, UIntPtr extra);

    internal delegate IntPtr KeyboardCallback(int code, IntPtr message, IntPtr data);
    [DllImport("user32.dll", SetLastError = true)]
    internal static extern IntPtr SetWindowsHookEx(int id, KeyboardCallback callback, IntPtr module, uint thread);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    internal static extern IntPtr GetModuleHandle(string name);
    [DllImport("user32.dll")] internal static extern bool UnhookWindowsHookEx(IntPtr hook);
    [DllImport("user32.dll")]
    internal static extern IntPtr CallNextHookEx(IntPtr hook, int code, IntPtr message, IntPtr data);

    internal static bool Down(int key) { return GetAsyncKeyState(key) < 0; }
    internal static void Mouse(bool down) { mouse_event(down ? 2u : 4u, 0, 0, 0, UIntPtr.Zero); }
    internal static void E(bool down) { keybd_event(0x45, 0x12, down ? 0u : 2u, UIntPtr.Zero); }
}

sealed class Indicator : Form
{
    int mode;
    int secondsRemaining;
    bool gameFocused;
    bool clayOnly;
    bool includeDirt;
    bool compact;
    string[] legend = new string[0];
    string coordinates = "";
    const int HeaderHeight = 34;
    const int LegendLineHeight = 19;
    readonly Font legendFont = new Font("Segoe UI", 9);

    public Indicator()
    {
        FormBorderStyle = FormBorderStyle.None;
        StartPosition = FormStartPosition.Manual;
        ShowInTaskbar = false;
        TopMost = true;
        Opacity = 0.96;
        ClientSize = new Size(165, 34);
        Font = new Font("Segoe UI", 10, FontStyle.Bold);
        DoubleBuffered = true;
    }

    protected override bool ShowWithoutActivation { get { return true; } }
    protected override CreateParams CreateParams
    {
        get
        {
            var cp = base.CreateParams;
            // No activation, tool window, layered window, and click-through.
            cp.ExStyle |= 0x08000000 | 0x80 | 0x80000 | 0x20;
            return cp;
        }
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        bool waiting = secondsRemaining > 0;
        Color border = waiting ? Color.Gold : gameFocused ? Color.LimeGreen : Color.Red;
        Color background = waiting ? Color.FromArgb(46, 39, 19) :
            mode == 0 ? Color.FromArgb(124, 39, 49) :
            mode == 1 ? Color.FromArgb(19, 94, 63) : Color.FromArgb(30, 74, 137);
        e.Graphics.Clear(border);
        var content = new Rectangle(3, 3, ClientSize.Width - 6, HeaderHeight - 6);
        using (var brush = new SolidBrush(background))
            e.Graphics.FillRectangle(brush, content);

        string caption = mode == 0 ? "S  ·  Стоп" : mode == SettingsWindow.MouseOnlyMode ? "Само ляв бутон" : mode == 1 ? "Ляв бутон + E" :
            mode == SettingsWindow.HoldMode ? "Докато държа" : "Само E";
        if (clayOnly && !waiting)
            caption += includeDirt ? " · Clay + Dirt" : " · Само Clay";
        if (waiting)
        {
            int x = content.Left + 48;
            int y = content.Top + content.Height / 2;
            using (var pen = new Pen(Color.Gold, 2))
            {
                e.Graphics.DrawEllipse(pen, x - 7, y - 7, 14, 14);
                e.Graphics.DrawLine(pen, x, y - 4, x, y);
                e.Graphics.DrawLine(pen, x, y, x + 3, y + 2);
            }
            int inset = 64;
            content.X += inset;
            content.Width -= 2 * inset - 26;
            caption = secondsRemaining + " сек";
        }
        TextRenderer.DrawText(e.Graphics, caption, Font, content, Color.White,
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
        if (!compact && (legend.Length > 0 || coordinates.Length > 0))
        {
            var panel = new Rectangle(3, HeaderHeight, ClientSize.Width - 6, ClientSize.Height - HeaderHeight - 3);
            using (var brush = new SolidBrush(Color.FromArgb(30, 33, 39)))
                e.Graphics.FillRectangle(brush, panel);
            int legendTop = HeaderHeight + 4;
            if (coordinates.Length > 0)
            {
                TextRenderer.DrawText(e.Graphics, coordinates, legendFont,
                    new Rectangle(10, legendTop, ClientSize.Width - 20, LegendLineHeight),
                    Color.LightSkyBlue, TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
                legendTop += LegendLineHeight;
            }
            for (int i = 0; i < legend.Length; i++)
                TextRenderer.DrawText(e.Graphics, legend[i], legendFont,
                    new Rectangle(10, legendTop + i * LegendLineHeight, ClientSize.Width - 20, LegendLineHeight),
                    Color.White, TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
        }
    }

    public void SetLegend(string[] lines)
    {
        if (legend.Length == lines.Length)
        {
            bool same = true;
            for (int i = 0; i < lines.Length; i++)
                if (legend[i] != lines[i]) { same = false; break; }
            if (same) return;
        }
        legend = lines;
        ResizeOverlay();
        Invalidate();
    }

    public void SetCoordinates(string value)
    {
        if (coordinates == value) return;
        coordinates = value;
        ResizeOverlay();
        Invalidate();
    }

    void ResizeOverlay()
    {
        int width = clayOnly ? 235 : 165;
        foreach (string line in legend)
            width = Math.Max(width, TextRenderer.MeasureText(line, legendFont).Width + 24);
        if (coordinates.Length > 0)
            width = Math.Max(width, Math.Max(250, TextRenderer.MeasureText(coordinates, legendFont).Width + 24));
        int rows = compact ? 0 : legend.Length + (coordinates.Length > 0 ? 1 : 0);
        ClientSize = new Size(width, HeaderHeight + (rows == 0 ? 0 : 11 + LegendLineHeight * rows));
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) legendFont.Dispose();
        base.Dispose(disposing);
    }

    public void UpdateDisplay(int nextMode, bool nextGameFocused, int nextSeconds, bool nextClayOnly, bool nextIncludeDirt, Rectangle bounds, bool bottom, bool nextCompact)
    {
        if (mode != nextMode || gameFocused != nextGameFocused || secondsRemaining != nextSeconds || clayOnly != nextClayOnly || includeDirt != nextIncludeDirt || compact != nextCompact)
        {
            mode = nextMode;
            gameFocused = nextGameFocused;
            secondsRemaining = nextSeconds;
            clayOnly = nextClayOnly;
            includeDirt = nextIncludeDirt;
            compact = nextCompact;
            ResizeOverlay();
            Invalidate();
        }

        var position = new Point(bounds.Right - Width - 14, bottom ? bounds.Bottom - Height - 100 : bounds.Top + 14);
        if (Location != position)
            Location = position;
    }
}

sealed class ToggleSwitch : CheckBox
{
    public ToggleSwitch(string text)
    {
        Text = text;
        Size = new Size(172, 34);
        DoubleBuffered = true;
        CheckedChanged += delegate { Invalidate(); };
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        e.Graphics.Clear(BackColor);
        var track = new Rectangle(4, (Height - 18) / 2, 32, 18);
        e.Graphics.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
        using (var brush = new SolidBrush(!Enabled ? Color.FromArgb(64, 69, 78) : Checked ? Color.FromArgb(212, 138, 103) : Color.FromArgb(75, 81, 92)))
        {
            e.Graphics.FillEllipse(brush, track.X, track.Y, 18, 18);
            e.Graphics.FillRectangle(brush, track.X + 9, track.Y, 14, 18);
            e.Graphics.FillEllipse(brush, track.Right - 18, track.Y, 18, 18);
        }
        using (var thumb = new SolidBrush(Enabled ? Color.FromArgb(248, 246, 244) : Color.FromArgb(144, 148, 157)))
            e.Graphics.FillEllipse(thumb, Checked ? track.Right - 14 : track.X + 3, track.Y + 3, 12, 12);

        TextRenderer.DrawText(e.Graphics, Text, Font, new Rectangle(45, 0, Width - 45, Height), Enabled ? ForeColor : SystemColors.GrayText,
            TextFormatFlags.Left | TextFormatFlags.VerticalCenter);
        if (Focused && ShowFocusCues)
            ControlPaint.DrawFocusRectangle(e.Graphics, ClientRectangle);
    }
}

sealed class DarkChoice : Button
{
    public readonly System.Collections.Generic.List<object> Items = new System.Collections.Generic.List<object>();
    int selected = -1;
    bool hover;
    public event EventHandler SelectedIndexChanged;
    public int SelectedIndex
    {
        get { return selected; }
        set {
            if (value < -1 || value >= Items.Count) throw new ArgumentOutOfRangeException("value");
            if (selected == value) return;
            selected = value; Text = value < 0 ? "" : Items[value].ToString(); Invalidate();
            if (SelectedIndexChanged != null) SelectedIndexChanged(this, EventArgs.Empty);
        }
    }
    public DarkChoice() {
        Height=32; FlatStyle=FlatStyle.Flat; UseVisualStyleBackColor=false;
        FlatAppearance.BorderSize=0; Cursor=Cursors.Hand; DoubleBuffered=true;
        MouseEnter += delegate { hover=true; Invalidate(); };
        MouseLeave += delegate { hover=false; Invalidate(); };
    }
    protected override void OnPaint(PaintEventArgs e) {
        Color bg=hover?ControlPaint.Light(BackColor,0.12f):BackColor;
        e.Graphics.Clear(bg);
        using(var p=new Pen(FlatAppearance.BorderColor)) e.Graphics.DrawRectangle(p,0,0,Width-1,Height-1);
        TextRenderer.DrawText(e.Graphics,Text,Font,new Rectangle(7,0,Math.Max(1,Width-30),Height),ForeColor,TextFormatFlags.VerticalCenter|TextFormatFlags.Left|TextFormatFlags.EndEllipsis);
        using(var p=new Pen(ForeColor,1.5f)) { e.Graphics.DrawLine(p,Width-20,Height/2-2,Width-15,Height/2+3); e.Graphics.DrawLine(p,Width-15,Height/2+3,Width-10,Height/2-2); }
        if(Focused && ShowFocusCues) ControlPaint.DrawFocusRectangle(e.Graphics,Rectangle.Inflate(ClientRectangle,-3,-3));
    }
    protected override void OnClick(EventArgs e) {
        base.OnClick(e);
        var menu=new ContextMenuStrip { BackColor=BackColor, ForeColor=ForeColor, ShowImageMargin=false, ShowCheckMargin=false, Font=Font, Renderer=new ChoiceRenderer(BackColor,ForeColor,FlatAppearance.BorderColor) };
        for(int i=0;i<Items.Count;i++) { int index=i; var item=new ToolStripMenuItem((i==selected?"✓  ":"    ")+Items[i].ToString()) { ForeColor=ForeColor, BackColor=BackColor, AutoSize=false, Size=new Size(Math.Max(Width,190),32) }; item.Click+=delegate { SelectedIndex=index; }; menu.Items.Add(item); }
        // Closed can fire before ToolStrip finishes dispatching the selected item.
        // Dispose only after the current UI message has completed.
        menu.Closed += delegate {
            if (IsDisposed || Disposing || !IsHandleCreated) return;
            BeginInvoke((MethodInvoker)delegate { if (!menu.IsDisposed) menu.Dispose(); });
        };
        menu.Show(this,new Point(0,Height));
    }
    protected override bool ProcessCmdKey(ref Message msg, Keys keyData) {
        if(keyData==Keys.Down || keyData==Keys.Up) { if(Items.Count>0) SelectedIndex=Math.Max(0,Math.Min(Items.Count-1,selected+(keyData==Keys.Down?1:-1))); return true; }
        if(keyData==(Keys.Alt|Keys.Down) || keyData==Keys.F4) { OnClick(EventArgs.Empty); return true; }
        return base.ProcessCmdKey(ref msg,keyData);
    }
    sealed class ChoiceRenderer : ToolStripProfessionalRenderer {
        public ChoiceRenderer(Color bg,Color ink,Color border):base(new ChoiceColors(bg,ink,border)) { RoundedEdges=false; }
    }
    sealed class ChoiceColors : ProfessionalColorTable {
        readonly Color bg,ink,border;
        public ChoiceColors(Color b,Color i,Color r) { bg=b;ink=i;border=r; UseSystemColors=false; }
        public override Color ToolStripDropDownBackground { get { return bg; } }
        public override Color MenuBorder { get { return border; } }
        public override Color MenuItemBorder { get { return border; } }
        public override Color MenuItemSelected { get { return ControlPaint.Light(bg,0.18f); } }
        public override Color MenuItemSelectedGradientBegin { get { return MenuItemSelected; } }
        public override Color MenuItemSelectedGradientEnd { get { return MenuItemSelected; } }
    }
}
sealed class AccentRadio : RadioButton
{
    public AccentRadio() { AutoSize=true; DoubleBuffered=true; CheckedChanged+=delegate { Invalidate(); }; }
    protected override void OnPaint(PaintEventArgs e) {
        e.Graphics.Clear(BackColor); e.Graphics.SmoothingMode=System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
        Color accent=Color.FromArgb(212,138,103); int y=(Height-15)/2;
        using(var p=new Pen(Checked?accent:ForeColor,1.5f)) e.Graphics.DrawEllipse(p,2,y,14,14);
        if(Checked) using(var b=new SolidBrush(accent)) e.Graphics.FillEllipse(b,5,y+3,8,8);
        TextRenderer.DrawText(e.Graphics,Text,Font,new Rectangle(21,0,Math.Max(1,Width-21),Height),ForeColor,TextFormatFlags.VerticalCenter|TextFormatFlags.Left);
        if(Focused&&ShowFocusCues) ControlPaint.DrawFocusRectangle(e.Graphics,ClientRectangle);
    }
    public override Size GetPreferredSize(Size proposedSize) { var z=TextRenderer.MeasureText(Text,Font); return new Size(z.Width+23,Math.Max(23,z.Height+4)); }
}
sealed class SettingsWindow : Form
{
    static readonly string[] Modifiers = {
        "Без модификатор", "Ctrl", "Alt", "Ctrl + Alt", "Shift", "Ctrl + Shift", "Alt + Shift", "Ctrl + Alt + Shift"
    };
    const int OriginalShortcutCount = 3;
    const int OriginalIntervalCount = 2;
    const int ExitAction = 3;
    internal const int HoldMode = 4;
    internal const int MouseOnlyMode = 7;
    readonly DarkChoice gameChoice = new DarkChoice { Width = 260, Anchor = AnchorStyles.Left };
    readonly System.Collections.Generic.List<string[]> profiles = new System.Collections.Generic.List<string[]>();
    string ProfilesPath { get { return Path.Combine(Path.GetDirectoryName(settingsPath), "games.tsv"); } }
    bool changingProfile;
    TableLayoutPanel macroGrid;
    TableLayoutPanel bwlGroup, oxyGroup;
    readonly System.Collections.Generic.List<TableLayoutPanel> digModGroups = new System.Collections.Generic.List<TableLayoutPanel>();
    readonly CheckBox whaleProtection = new ToggleSwitch("Защита от щети на китовете");
    readonly Label whaleStatus = new Label { AutoSize=true, MaximumSize=new Size(650,0), Tag="muted" };
    Button installWhalePlugin;
    readonly CheckBox toxicProtection = new ToggleSwitch("Защита от нов Toxic Sludge");
    readonly Label toxicStatus = new Label { AutoSize=true, MaximumSize=new Size(650,0), Tag="muted" };
    Button installToxicPlugin;
    string ToxicFlag { get { return Path.Combine(Path.GetDirectoryName(settingsPath), "bwl-toxic-sludge-protection.enabled"); } }
    string ToxicStatusFile { get { return Path.Combine(Path.GetDirectoryName(settingsPath), "bwl-toxic-sludge-protection.status"); } }
    string WhaleFlag { get { return Path.Combine(Path.GetDirectoryName(settingsPath), "bwl-whale-protection.enabled"); } }
    string BwlPathFile { get { return Path.Combine(Path.GetDirectoryName(settingsPath), "bwl-executable.txt"); } }
    string WhaleStatusFile { get { return Path.Combine(Path.GetDirectoryName(settingsPath), "bwl-whale-protection.status"); } }
    static bool IsBwlProcess(string process) {
        return string.Equals(process,"Before We Leave",StringComparison.OrdinalIgnoreCase) ||
            string.Equals(process,"BeforeWeLeave",StringComparison.OrdinalIgnoreCase);
    }
    bool IsBwlSelected() { return IsBwlProcess(selectedGameProcess); }
    bool IsOxySelected() { return string.Equals(selectedGameProcess,"Oxygen Train",StringComparison.OrdinalIgnoreCase); }
    bool HasMods() { return IsDigSelected() || IsBwlSelected() || IsOxySelected(); }
    string ResolveBwlExecutable() {
        try {
            if(IsBwlSelected() && File.Exists(selectedGameExecutable) && IsBwlProcess(Path.GetFileNameWithoutExtension(selectedGameExecutable))) return selectedGameExecutable;
            if(File.Exists(BwlPathFile)) {
                string path=File.ReadAllText(BwlPathFile).Trim();
                if(File.Exists(path) && IsBwlProcess(Path.GetFileNameWithoutExtension(path))) return path;
            }
            string root=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "Steam", "steamapps", "common", "Before We Leave");
            foreach(string name in new[]{"Before We Leave.exe","BeforeWeLeave.exe"}) { string path=Path.Combine(root,name); if(File.Exists(path)) return path; }
        } catch(IOException) {} catch(UnauthorizedAccessException) {} catch(ArgumentException) {}
        return "";
    }
    static int BwlProcessId() {
        try {
            foreach(string name in new[]{"Before We Leave","BeforeWeLeave"}) {
                var processes=Process.GetProcessesByName(name); int id=0;
                try { if(processes.Length>0) id=processes[0].Id; }
                finally { foreach(var proc in processes) proc.Dispose(); }
                if(id!=0) return id;
            }
            return 0;
        } catch(InvalidOperationException) { return -1; } catch(System.ComponentModel.Win32Exception) { return -1; }
    }
    void UpdateWhaleControls() {
        if(bwlGroup==null || !IsBwlSelected()) return;
        string exe=ResolveBwlExecutable();
        bool installed=exe.Length>0 && File.Exists(Path.Combine(Path.GetDirectoryName(exe),"BepInEx","plugins","WhaleProtection.dll"));
        int pid=BwlProcessId(); bool enabled=File.Exists(WhaleFlag);
        whaleProtection.Checked=enabled; whaleProtection.Enabled=installed && pid==0;
        installWhalePlugin.Enabled=pid==0;
        string message;
        if(!installed) message="Плъгинът не е инсталиран. Избери „Инсталирай мода“.";
        else if(pid==0) message=enabled?"Защитата е заявена за следващото стартиране.":"Щетите са включени за следващото стартиране.";
        else {
            message="Играта работи. Превключването изисква рестарт.";
            try {
                if(File.Exists(WhaleStatusFile)) {
                    string[] parts=File.ReadAllText(WhaleStatusFile).Trim().Split('|');
                    if(parts.Length==2 && parts[0]==pid.ToString()) {
                        if(parts[1]=="enabled") message="Модът потвърди активна защита. Затвори играта за промяна.";
                        else if(parts[1]=="disabled") message="Модът потвърди: щетите са включени. Затвори играта за промяна.";
                        else if(parts[1]=="error") message="Защитата НЕ е активна. Провери BepInEx/LogOutput.log.";
                    }
                }
            } catch(IOException) {} catch(UnauthorizedAccessException) {}
        }
        if(whaleStatus.Text!=message) whaleStatus.Text=message;
        UpdateToxicControls(exe,pid);
    }
    void UpdateToxicControls(string exe,int pid) {
        bool installed=exe.Length>0 && File.Exists(Path.Combine(Path.GetDirectoryName(exe),"BepInEx","plugins","ToxicSludgeProtection.dll"));
        bool enabled=File.Exists(ToxicFlag);
        toxicProtection.Checked=enabled; toxicProtection.Enabled=installed && pid==0;
        installToxicPlugin.Enabled=pid==0;
        string message;
        if(!installed) message="Плъгинът не е инсталиран. Избери „Инсталирай Toxic Sludge мода“.";
        else if(pid==0) message=enabled?"Защитата е заявена след Decontamination при следващото стартиране.":"Появата на Toxic Sludge е нормална.";
        else {
            message="Играта работи. Превключването изисква рестарт.";
            try {
                if(File.Exists(ToxicStatusFile)) {
                    string[] parts=File.ReadAllText(ToxicStatusFile).Trim().Split('|');
                    if(parts.Length==2 && parts[0]==pid.ToString()) {
                        if(parts[1]=="enabled") message="Активна при последната проверка: нов Toxic Sludge от замърсяване е блокиран.";
                        else if(parts[1]=="waiting") message="Модът е зареден. Изчаква проверка след изучаване на Decontamination.";
                        else if(parts[1]=="disabled") message="Модът потвърди: защитата е изключена.";
                        else if(parts[1]=="error") message="Защитата НЕ е активна. Провери BepInEx/LogOutput.log.";
                    }
                }
            } catch(IOException) {} catch(UnauthorizedAccessException) {}
        }
        if(toxicStatus.Text!=message) toxicStatus.Text=message;
    }
    void ChangeToxicProtection() {
        try {
            if(!IsBwlSelected() || BwlProcessId()!=0) { status.Text="Затвори Before We Leave преди промяна."; return; }
            if(toxicProtection.Checked) { Directory.CreateDirectory(Path.GetDirectoryName(ToxicFlag)); File.WriteAllText(ToxicFlag, ""); }
            else File.Delete(ToxicFlag);
            ShowSaved();
        } catch(IOException) { status.Text="Настройката за Toxic Sludge не може да се запази."; }
        catch(UnauthorizedAccessException) { status.Text="Настройката за Toxic Sludge не може да се запази."; }
        finally { UpdateWhaleControls(); }
    }
    void InstallToxicPlugin() {
        if(!IsBwlSelected() || BwlProcessId()!=0) { status.Text="Затвори Before We Leave преди инсталация."; return; }
        try {
            string script=Path.Combine(Application.StartupPath,"Install-BWL-Toxic-Mod.cmd");
            if(!File.Exists(script)) { status.Text="Липсва Install-BWL-Toxic-Mod.cmd. Разархивирай целия пакет."; return; }
            var info=new ProcessStartInfo(script) { WorkingDirectory=Application.StartupPath,UseShellExecute=true };
            string exe=ResolveBwlExecutable();
            if(exe.Length>0) info.Arguments="\""+Path.GetDirectoryName(exe)+"\"";
            Process.Start(info);
        } catch(System.ComponentModel.Win32Exception e) { status.Text="Инсталаторът не може да се стартира. "+e.Message; }
        catch(InvalidOperationException e) { status.Text="Инсталаторът не може да се стартира. "+e.Message; }
    }
    void ChangeWhaleProtection() {
        try {
            if(!IsBwlSelected() || BwlProcessId()!=0) { status.Text="Затвори Before We Leave преди промяна."; return; }
            if(whaleProtection.Checked) { Directory.CreateDirectory(Path.GetDirectoryName(WhaleFlag)); File.WriteAllText(WhaleFlag, ""); }
            else File.Delete(WhaleFlag);
            ShowSaved();
        } catch(IOException) { status.Text="Настройката за китовете не може да се запази."; }
        catch(UnauthorizedAccessException) { status.Text="Настройката за китовете не може да се запази."; }
        finally { UpdateWhaleControls(); }
    }
    void InstallWhalePlugin() {
        if(!IsBwlSelected() || BwlProcessId()!=0) { status.Text="Затвори Before We Leave преди инсталация."; return; }
        try {
            string script=Path.Combine(Application.StartupPath,"Install-BWL-Mod.cmd");
            if(!File.Exists(script)) { status.Text="Липсва Install-BWL-Mod.cmd. Разархивирай целия пакет."; return; }
            Process.Start(new ProcessStartInfo(script) { WorkingDirectory=Application.StartupPath,UseShellExecute=true });
        } catch(System.ComponentModel.Win32Exception e) { status.Text="Инсталаторът не може да се стартира. "+e.Message; }
        catch(InvalidOperationException e) { status.Text="Инсталаторът не може да се стартира. "+e.Message; }
    }
    void LoadProfiles() {
        profiles.Add(new[]{"DIG", "Dig", ""});
        profiles.Add(new[]{"OxyRail", "Oxygen Train", ""});
        try { if(File.Exists(ProfilesPath)) foreach(string line in File.ReadAllLines(ProfilesPath)) {
            var parts=line.Split('\t'); if(parts.Length==3 && parts[1].Length>0) PutProfile(parts[0],parts[1],parts[2]);
        }} catch(IOException) {} catch(UnauthorizedAccessException) {}
        if(selectedGameProcess.Length>0 && !profiles.Exists(x=>string.Equals(x[1],selectedGameProcess,StringComparison.OrdinalIgnoreCase)))
            PutProfile(selectedGameProcess,selectedGameProcess,selectedGameExecutable);
        if(!profiles.Exists(x=>IsBwlProcess(x[1]))) {
            string exe=ResolveBwlExecutable();
            PutProfile("Before We Leave", exe.Length>0?Path.GetFileNameWithoutExtension(exe):"Before We Leave",exe);
        }
    }
    void PutProfile(string name,string process,string executable) {
        int i=profiles.FindIndex(x=>string.Equals(x[1],process,StringComparison.OrdinalIgnoreCase));
        var entry=new[]{name,process,executable}; if(i<0) profiles.Add(entry); else profiles[i]=entry;
    }
    void SaveProfiles() {
        try { Directory.CreateDirectory(Path.GetDirectoryName(ProfilesPath)); File.WriteAllLines(ProfilesPath,profiles.ConvertAll(x=>string.Join("\t",x)).ToArray()); }
        catch(IOException) { status.Text="Профилите не могат да се запазят."; } catch(UnauthorizedAccessException) { status.Text="Профилите не могат да се запазят."; }
    }
    void RefreshProfiles() {
        changingProfile=true;
        try { gameChoice.Items.Clear(); foreach(var entry in profiles) gameChoice.Items.Add(entry[0]);
            gameChoice.SelectedIndex=profiles.FindIndex(x=>string.Equals(x[1],selectedGameProcess,StringComparison.OrdinalIgnoreCase));
        } finally { changingProfile=false; }
    }
    void ApplyProfileUI() {
        if(macroGrid==null) return;
        bool dig=IsDigSelected();
        foreach(Control c in macroGrid.Controls) {
            int row=macroGrid.GetRow(c), col=macroGrid.GetColumn(c);
            if(row==1 && col==0) c.Text=dig?"Ляв бутон + E":"Само ляв бутон";
            if(row==2 || row==3 || row==4 || col==3) c.Visible=dig;
        }
        tabButtons[1].Enabled=HasMods();
        foreach(var group in digModGroups) group.Visible=dig;
        if(oxyGroup!=null) oxyGroup.Visible=IsOxySelected();
        if(bwlGroup!=null) bwlGroup.Visible=IsBwlSelected();
        if(!HasMods() && selectedTab==1) SelectTab(0,false);
        UpdateWhaleControls();
        RefreshLegend();
    }
    const int ClayAction = 5;
    const int BlueprintAction = 6;
    const int BlueprintShortcutIndex = BlueprintAction - 1;
    const int BlueprintDefault = 0x179;
    const int ExitShortcut = 0x17A;
    const int ClayShortcutIndex = ClayAction - 1;
    readonly CheckBox clayOption = new ToggleSwitch("Само Clay");
    readonly CheckBox dirtOption = new ToggleSwitch("Включи и Dirt");
    readonly CheckBox goldOption = new ToggleSwitch("Разреши торбите със злато");
    readonly CheckBox luckyOption = new ToggleSwitch("Разреши Lucky Box");
    readonly CheckBox breakAllOption = new ToggleSwitch("Чупи всички блокове");
    readonly DarkChoice legendPosition = new DarkChoice { Width = 260, Anchor = AnchorStyles.Left };
    readonly RadioButton legendNormal = new AccentRadio { Text = "Нормален", AutoSize = true };
    readonly RadioButton legendSmall = new AccentRadio { Text = "Малък", AutoSize = true };
    string LegendSizePath { get { return Path.Combine(Path.GetDirectoryName(settingsPath), "legend-size.txt"); } }
    readonly CheckBox legendOutside = new ToggleSwitch("Показвай легендата извън играта");
    string LegendPath { get { return Path.Combine(Path.GetDirectoryName(settingsPath), "legend-position.txt"); } }
    Rectangle lastGameBounds = Rectangle.Empty;
    readonly CheckBox backpackLamp = new ToggleSwitch("Лампа в раницата");
    readonly CheckBox blueprintHint = new ToggleSwitch("Blueprint подсказка");
    string DirtFlag { get { return Path.Combine(Path.GetDirectoryName(clayFlag), "clay-include-dirt.enabled"); } }
    readonly string clayFlag = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "GameMacro", "clay-only.enabled");
    bool clayOnly;
    bool includeDirt;
    const int HoldShortcutIndex = HoldMode - 1;
    const int HoldIntervalIndex = OriginalIntervalCount;
    readonly DarkChoice[] modifiers = new DarkChoice[BlueprintAction];
    readonly Button[] keys = new Button[BlueprintAction];
    readonly int[] selectedKeys = new int[BlueprintAction];
    readonly CheckBox rightClickOption = new ToggleSwitch("Десният бутон на мишката спира активния режим") { Width=620 };
    static readonly Color Canvas = Color.FromArgb(27, 29, 34);
    static readonly Color Surface = Color.FromArgb(38, 41, 48);
    static readonly Color Border = Color.FromArgb(77, 84, 98);
    static readonly Color Ink = Color.FromArgb(239, 241, 246);
    static readonly Color MutedInk = Color.FromArgb(176, 184, 199);
    readonly System.Windows.Forms.Timer saveNotice = new System.Windows.Forms.Timer { Interval=3000 };
    bool gameRunning;
    long nextGameCheck;
    string checkedGame="";
    Panel gameDot;
    TableLayoutPanel clayGrid;
    readonly Label gameLabel = new Label { AutoSize = true, MaximumSize = new Size(240, 0) };
    readonly Label gameStatus = new Label { AutoSize = true };
    readonly CheckBox orderProgressOption = new ToggleSwitch("Отчитай наличните изделия");
    readonly System.Windows.Forms.Timer themeTimer = new System.Windows.Forms.Timer { Interval = 750 };
    Icon appIcon;
    [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);
    TableLayoutPanel themeHeader;
    readonly ToolTip tips = new ToolTip { AutoPopDelay = 8000, InitialDelay = 500, ReshowDelay = 150 };
    readonly NotifyIcon tray = new NotifyIcon();
    readonly Panel[] pages = new Panel[3];
    readonly Button[] tabButtons = new Button[3];
    int selectedTab;
    bool uiReady;
    bool saving;
    string TabPath { get { return Path.Combine(Path.GetDirectoryName(settingsPath), "last-tab.txt"); } }
    bool darkTheme = true;

    readonly int ownProcessId = Process.GetCurrentProcess().Id;
    string gameProcess = "";
    string selectedGameProcess = "";
    string selectedGameExecutable = "";
    Button launchGame;
    long selectGameAt;
    IntPtr observedForeground;
    string foregroundProcess = "";
    readonly bool[] heldKeys = new bool[256];
    readonly Native.KeyboardCallback keyboardCallback;
    IntPtr keyboardHook;
    int captureIndex = -1;
    int capturedKey;
    int swallowedKey;
    int requested;
    IntPtr requestedWindow;
    bool stopOnRightClick;
    bool previousRightClick;
    const int MinimumInterval = 100;
    const int MaximumInterval = 60000;
    readonly NumericUpDown[] intervalFields = new NumericUpDown[OriginalIntervalCount + 1];
    readonly int[] intervals = { 500, 500, 500 };
    readonly int[] shortcuts = { 0x174, 0x175, ExitShortcut, 0x176, 0x177, BlueprintDefault };
    readonly Label status = new Label { AutoSize = true };
    readonly Indicator indicator = new Indicator();
    readonly System.Windows.Forms.Timer timer = new System.Windows.Forms.Timer { Interval = 15 };
    readonly Stopwatch clock = Stopwatch.StartNew();
    readonly string settingsPath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "GameMacro", "shortcuts.txt");

    int mode;
    IntPtr target;
    bool eDown;
    bool holdReleased;
    long nextPress;
    long releaseAt;

    public SettingsWindow()
    {
        keyboardCallback = ReadKeyboard;
        Text = "GameMacro 1.4.0";
        try { appIcon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); if (appIcon != null) Icon = appIcon; } catch (Exception) { }
        StartPosition = FormStartPosition.CenterScreen;
        Font = new Font("Segoe UI", 10);
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;

        BackColor = Canvas;
        ForeColor = Ink;
        var grid = new TableLayoutPanel { AutoSize = true, ColumnCount = 4, RowCount = 22, Padding = new Padding(20), Dock = DockStyle.Fill };
        for (int row = 0; row < grid.RowCount; row++)
            grid.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 235));
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 174));
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 114));
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 109));

        var header = new TableLayoutPanel { AutoSize = true, Dock = DockStyle.Fill, ColumnCount = 3,
            BackColor = Surface, Padding = new Padding(12), Margin = new Padding(0, 0, 0, 10) };
        themeHeader = header;
        header.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        header.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        header.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        gameLabel.Font = new Font(Font.FontFamily, 15, FontStyle.Bold);
        header.Controls.Add(gameChoice, 0, 0);
        var gameState=new FlowLayoutPanel { AutoSize=true, WrapContents=false, Margin=Padding.Empty, Tag="surface" };
        gameDot=new Panel { Size=new Size(12,12), Margin=new Padding(3,5,4,0), Tag="surface" };
        gameDot.Paint+=delegate(object sender,PaintEventArgs e) { e.Graphics.SmoothingMode=System.Drawing.Drawing2D.SmoothingMode.AntiAlias; using(var b=new SolidBrush(gameRunning?Color.FromArgb(72,187,115):Color.FromArgb(125,132,144))) e.Graphics.FillEllipse(b,1,1,10,10); };
        gameState.Controls.Add(gameDot); gameState.Controls.Add(gameStatus); header.Controls.Add(gameState,0,1);
        grid.Controls.Add(header, 0, 0);
        grid.SetColumnSpan(header, 4);

        AddSection(grid, "Плъгини", 1);
        grid.Controls.Add(new Label { Text = "Интервал", AutoSize = true, Tag = "muted", ForeColor = MutedInk,
            Anchor = AnchorStyles.Left }, 3, 1);
        AddSection(grid, "Модове", 6);
        AddSection(grid, "Настройки", 14);
        grid.Controls.Add(new Label { Text = "Изход от програмата", AutoSize = true,
            Tag = "muted", ForeColor = MutedInk, Anchor = AnchorStyles.Left }, 0, 15);
        var exitKey = new Label { Text = "F11", Tag = "keycap", BackColor = Surface, TextAlign = ContentAlignment.MiddleCenter,
            Size = new Size(106, 30) };
        grid.Controls.Add(exitKey, 2, 15);
        var holdHint = new Label { Text = "Пусни клавиша, за да спреш.", AutoSize = true,
            Tag = "muted", ForeColor = MutedInk, Margin = new Padding(3, 0, 3, 5) };
        grid.Controls.Add(holdHint, 0, 5);
        grid.SetColumnSpan(holdHint, 4);
        LoadSettings();
        LoadProfiles();
        if(selectedGameProcess.Length==0) selectedGameProcess=gameProcess="Dig";
        RefreshProfiles();
        gameChoice.SelectedIndexChanged += delegate {
            if(changingProfile || gameChoice.SelectedIndex<0) return;
            ChangeMode(0,IntPtr.Zero); requested=0; selectGameAt=0;
            var entry=profiles[gameChoice.SelectedIndex]; selectedGameProcess=gameProcess=entry[1]; selectedGameExecutable=entry[2];
            UpdateGameLabel(); ApplyProfileUI(); AutoSave(); SaveProfiles();
        };
        string[] actions = { "Ляв бутон + E", "Само E", "", "Докато държа", "Само Clay", "Blueprint подсказка" };
        int[] rows = { 2, 3, 11, 4, 7, 11 };
        for (int i = 0; i < actions.Length; i++)
        {
            if (i + 1 == ExitAction)
                continue;
            int row = rows[i];
            if (i == ClayShortcutIndex)
            {
                clayOption.Anchor = AnchorStyles.Left;
                grid.Controls.Add(clayOption, 0, row);
            }
            else if (i == BlueprintShortcutIndex)
            {
                blueprintHint.Width = 231;
                blueprintHint.Anchor = AnchorStyles.Left;
                grid.Controls.Add(blueprintHint, 0, row);
            }
            else
                grid.Controls.Add(new Label { Text = actions[i], AutoSize = true, Anchor = AnchorStyles.Left }, 0, row);
            modifiers[i] = new DarkChoice { Width = 166, FlatStyle = FlatStyle.Flat,
                BackColor = Surface, ForeColor = Ink, Anchor = AnchorStyles.Left };
            modifiers[i].Items.AddRange(Modifiers);
            modifiers[i].SelectedIndex = (shortcuts[i] >> 8) - 1;
            grid.Controls.Add(modifiers[i], 1, row);
            selectedKeys[i] = shortcuts[i] & 255;
            int index = i;
            keys[i] = StyledButton(KeyName(selectedKeys[i]), false);
            keys[i].AutoSize = false;
            keys[i].Tag="keycap";
            keys[i].Size = new Size(106, 32);
            keys[i].Click += delegate
            {
                CancelCapture();
                captureIndex = index;
                keys[index].Text = "Натисни…";
            };
            keys[i].Leave += delegate { if (captureIndex == index) CancelCapture(); };
            grid.Controls.Add(keys[i], 2, row);
            if (i != ClayShortcutIndex && i != BlueprintShortcutIndex)
            {
                int intervalIndex = i == HoldShortcutIndex ? HoldIntervalIndex : i;
                intervalFields[intervalIndex] = new NumericUpDown {
                    Minimum = MinimumInterval, Maximum = MaximumInterval, Value = intervals[intervalIndex],
                    Width = 72, BackColor = Surface, ForeColor = Ink, AccessibleName = "Интервал за " + actions[i] + " в милисекунди"
                };
                var interval = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Anchor = AnchorStyles.Left,
                    Margin = Padding.Empty };
                interval.Controls.Add(intervalFields[intervalIndex]);
                interval.Controls.Add(new Label { Text = "ms", AutoSize = true, Tag = "muted", ForeColor = MutedInk,
                    Margin = new Padding(0, 5, 0, 0) });
                grid.Controls.Add(interval, 3, row);
            }
        }

        string blueprintFlag = Path.Combine(Path.GetDirectoryName(clayFlag), "blueprint-hint.enabled");
        blueprintHint.Checked = File.Exists(blueprintFlag);
        blueprintHint.CheckedChanged += delegate
        {
            try
            {
                if (blueprintHint.Checked)
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(blueprintFlag));
                    File.WriteAllText(blueprintFlag, "");
                }
                else
                    File.Delete(blueprintFlag);
                ShowSaved();
            }
            catch (IOException) { status.Text = "Настройката за Blueprint не може да се запази."; }
            catch (UnauthorizedAccessException) { status.Text = "Настройката за Blueprint не може да се запази."; }
        };
        grid.Controls.Add(new Label { Text = "12 сек", AutoSize = true, Tag = "muted", Anchor = AnchorStyles.Left }, 3, 11);

        var teleportHelp = new Label {
            Text = "Телепорт · дискове\nCtrl + F9: постави/премести база\nShift + F9: постави/премести мина\nE: използвай",
            AutoSize = true, Tag = "muted", Anchor = AnchorStyles.Left
        };
        grid.Controls.Add(teleportHelp, 0, 12);
        grid.SetColumnSpan(teleportHelp, 4);

        rightClickOption.Checked = stopOnRightClick;
        grid.Controls.Add(rightClickOption, 0, 16);
        grid.SetColumnSpan(rightClickOption, 4);
        var selectGame = StyledButton("Добави игра", false);
        selectGame.Anchor = AnchorStyles.Right;
        selectGame.Click += delegate
        {
            ChangeMode(0,IntPtr.Zero);
            requested = 0;
            selectGameAt = clock.ElapsedMilliseconds + 5000;
            status.Text = "Превключи към играта в следващите 5 секунди.";
            UpdateIndicator(Handle);
        };
        launchGame = StyledButton("Стартирай играта", false);
        launchGame.Anchor = AnchorStyles.Right;
        launchGame.Click += delegate { LaunchSelectedGame(); };
        header.Controls.Add(launchGame, 1, 0);
        header.SetRowSpan(launchGame, 2);
        header.Controls.Add(selectGame, 2, 0);
        header.SetRowSpan(selectGame, 2);
        UpdateGameLabel();
        status.Tag = "muted";
        status.ForeColor = MutedInk;
        status.MaximumSize = new Size(375, 0);
        status.Anchor = AnchorStyles.Left;
        clayOption.Checked = clayOnly = File.Exists(clayFlag);
        clayOption.Click += delegate { SetClayOnly(!clayOnly); };
        dirtOption.Anchor = AnchorStyles.Left;
        dirtOption.Checked = includeDirt = File.Exists(DirtFlag);
        dirtOption.Click += delegate { SetDirtOption(!includeDirt); };
        grid.Controls.Add(dirtOption, 0, 8);
        grid.SetColumnSpan(dirtOption, 2);
        AddFlagSwitch(grid, goldOption, "clay-include-gold.enabled", 0, 9, 2, 275);
        AddFlagSwitch(grid, luckyOption, "clay-include-lucky.enabled", 2, 9, 2, 215);
        AddFlagSwitch(grid, breakAllOption, "clay-break-all.enabled", 0, 10, 2, 275);
        AddFlagSwitch(grid, backpackLamp, "backpack-lamp.enabled", 0, 13, 4, 400);

        legendPosition.Items.AddRange(new object[] { "Горе вдясно", "Долу вдясно", "Скрита" });
        legendPosition.SelectedIndex = 1;
        legendNormal.Checked = true;
        try
        {
            int position;
            if (File.Exists(LegendPath) && int.TryParse(File.ReadAllText(LegendPath), out position) && position >= 0 && position <= 3)
            {
                legendPosition.SelectedIndex = position == 3 ? 1 : position;
                if (position == 3) legendSmall.Checked = true;
            }
            if (File.Exists(LegendSizePath))
                legendSmall.Checked = File.ReadAllText(LegendSizePath).Trim() == "small";
            legendNormal.Checked = !legendSmall.Checked;
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
        grid.Controls.Add(new Label { Text = "Позиция на легендата", AutoSize = true, Anchor = AnchorStyles.Left }, 0, 18);
        grid.Controls.Add(legendPosition, 1, 18);
        grid.SetColumnSpan(legendPosition, 3);
        grid.Controls.Add(new Label { Text = "Размер на легендата", AutoSize = true, Anchor = AnchorStyles.Left }, 0, 19);
        var sizeOptions = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Anchor = AnchorStyles.Left };
        sizeOptions.Controls.Add(legendNormal);
        sizeOptions.Controls.Add(legendSmall);
        grid.Controls.Add(sizeOptions, 1, 19);
        grid.SetColumnSpan(sizeOptions, 3);
        legendSmall.CheckedChanged += delegate
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(LegendSizePath));
                File.WriteAllText(LegendSizePath, legendSmall.Checked ? "small" : "normal");
                ShowSaved();
            }
            catch (IOException) { status.Text = "Размерът не може да се запази."; }
            catch (UnauthorizedAccessException) { status.Text = "Размерът не може да се запази."; }
            UpdateIndicator(Native.GetForegroundWindow());
        };
        AddFlagSwitch(grid, legendOutside, "legend-outside.enabled", 0, 20, 4, 400);
        legendPosition.SelectedIndexChanged += delegate
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(LegendPath));
                File.WriteAllText(LegendPath, legendPosition.SelectedIndex.ToString());
                ShowSaved();
            }
            catch (IOException) { status.Text = "Позицията не може да се запази."; }
            catch (UnauthorizedAccessException) { status.Text = "Позицията не може да се запази."; }
            UpdateIndicator(Native.GetForegroundWindow());
        };
        legendOutside.CheckedChanged += delegate { UpdateIndicator(Native.GetForegroundWindow()); };
        grid.Controls.Add(status, 0, 21);
        grid.SetColumnSpan(status, 2);
        BuildTabbedLayout(grid, header);
        darkTheme = ReadWindowsTheme();
        themeTimer.Tick += delegate { RefreshWindowsTheme(); };
        themeTimer.Start();
        HandleCreated += delegate { ApplyTitleTheme(); };
        ApplyTitleTheme();
        ApplyTheme(this);
        UpdateClayStyle();
        AutoSize = false;
        ClientSize = new Size(720, 680);
        SetupAutoSave();
        saveNotice.Tick+=delegate { saveNotice.Stop(); if(status.Text=="✓  Настройките са запазени") status.Text=""; };
        status.TextChanged+=delegate { if(status.Text!="✓  Настройките са запазени") { saveNotice.Stop(); status.ForeColor=ThemeMuted; } };
        SetupTray();
        uiReady = true;

        Deactivate += delegate { if (capturedKey == 0) CancelCapture(); };
        Shown += delegate
        {
            ChangeMode(0, IntPtr.Zero);
            UpdateIndicator(Native.GetForegroundWindow());
            keyboardHook = Native.SetWindowsHookEx(13, keyboardCallback, Native.GetModuleHandle(null), 0);
            if (keyboardHook == IntPtr.Zero)
            {
                MessageBox.Show(this, "Клавишите не могат да се следят.", Text);
                Close();
                return;
            }
            previousRightClick = Native.Down(2);
            timer.Start();
        };
        timer.Tick += delegate { Poll(); };
        FormClosed += delegate
        {
            tray.Visible = false;
            if (tray.ContextMenuStrip != null) tray.ContextMenuStrip.Dispose();
            tray.Dispose();
            themeTimer.Stop(); themeTimer.Dispose();
            if (appIcon != null) appIcon.Dispose();
            tips.Dispose();
            timer.Dispose();
            saveNotice.Dispose();
            if (keyboardHook != IntPtr.Zero)
                Native.UnhookWindowsHookEx(keyboardHook);
            ReleaseInputs();
            indicator.Dispose();
        };
    }

    TableLayoutPanel NewTabGrid(int rows)
    {
        var g = new TableLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink,
            Dock = DockStyle.Top, ColumnCount = 4, RowCount = rows, Padding = new Padding(12, 6, 12, 6),
            Margin = new Padding(0,0,0,7), Tag = "card" };
        g.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 235));
        g.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 174));
        g.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 114));
        g.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 109));
        for (int i=0;i<rows;i++) g.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        g.SizeChanged += delegate { RoundControl(g, 9); };
        return g;
    }

    static void RoundControl(Control c, int radius)
    {
        if (c.Width < radius*2 || c.Height < radius*2) return;
        using (var path = new System.Drawing.Drawing2D.GraphicsPath())
        {
            int d=radius*2, w=c.Width, h=c.Height;
            path.AddArc(0,0,d,d,180,90); path.AddArc(w-d,0,d,d,270,90);
            path.AddArc(w-d,h-d,d,d,0,90); path.AddArc(0,h-d,d,d,90,90); path.CloseFigure();
            Region old=c.Region; c.Region=new Region(path); if(old!=null) old.Dispose();
        }
    }

    void DrawSectionIcon(Graphics g, int kind, int x, int y, Color color)
    {
        var old=g.SmoothingMode; g.SmoothingMode=System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
        using(var p=new Pen(color,1.7f))
        {
            p.StartCap=p.EndCap=System.Drawing.Drawing2D.LineCap.Round;
            if(kind==0) { g.DrawRectangle(p,x+2,y+5,18,11); g.DrawLine(p,x+6,y+8,x+6,y+13); g.DrawLine(p,x+3,y+10,x+9,y+10); g.DrawEllipse(p,x+14,y+8,2,2); g.DrawEllipse(p,x+17,y+11,2,2); }
            else if(kind==1) { g.DrawRectangle(p,x+3,y+3,15,15); g.DrawLine(p,x+3,y+10,x+18,y+10); g.DrawLine(p,x+10,y+3,x+10,y+18); }
            else if(kind==2) { g.DrawRectangle(p,x+2,y+3,18,13); g.DrawLine(p,x+11,y+16,x+11,y+20); g.DrawLine(p,x+6,y+20,x+16,y+20); }
            else if(kind==3) { g.DrawLine(p,x+5,y+19,x+16,y+5); g.DrawArc(p,x+2,y+2,18,14,195,145); }
            else if(kind==4) { g.DrawEllipse(p,x+2,y+2,18,18); g.DrawLine(p,x+7,y+15,x+15,y+7); g.DrawLine(p,x+7,y+15,x+9,y+8); g.DrawLine(p,x+15,y+7,x+13,y+14); }
            else { g.DrawLine(p,x+2,y+7,x+20,y+7); g.DrawLine(p,x+16,y+3,x+20,y+7); g.DrawLine(p,x+16,y+11,x+20,y+7); g.DrawLine(p,x+20,y+15,x+2,y+15); g.DrawLine(p,x+6,y+11,x+2,y+15); g.DrawLine(p,x+6,y+19,x+2,y+15); }
        }
        g.SmoothingMode=old;
    }

    void RefreshTabButtons()
    {
        foreach(var b in tabButtons) if(b!=null) b.Invalidate();
    }

    void SelectTab(int index, bool persist)
    {
        if(index==1 && !HasMods()) index=0;
        CancelCapture(); selectedTab=index;
        for(int i=0;i<pages.Length;i++) pages[i].Visible=i==index;
        pages[index].BringToFront(); RefreshTabButtons();
        if(!persist) return;
        try { Directory.CreateDirectory(Path.GetDirectoryName(TabPath)); File.WriteAllText(TabPath,index.ToString()); ShowSaved(); }
        catch(IOException) { status.Text="Разделът не може да се запази."; }
        catch(UnauthorizedAccessException) { status.Text="Разделът не може да се запази."; }
    }

    void BuildTabbedLayout(TableLayoutPanel old, TableLayoutPanel header)
    {
        var root=new TableLayoutPanel { Dock=DockStyle.Fill, ColumnCount=1, RowCount=4, Padding=new Padding(12) };
        root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        root.RowStyles.Add(new RowStyle(SizeType.Absolute,63));
        root.RowStyles.Add(new RowStyle(SizeType.Percent,100));
        root.RowStyles.Add(new RowStyle(SizeType.Absolute,35));
        old.Controls.Remove(header); root.Controls.Add(header,0,0);
        old.Controls.Remove(status); status.MaximumSize=new Size(650,0); root.Controls.Add(status,0,3);
        var nav=new TableLayoutPanel { Dock=DockStyle.Fill, ColumnCount=3, RowCount=1, Margin=new Padding(0,0,0,8) };
        string[] titles={"Игра","Модове","Интерфейс"};
        for(int i=0;i<3;i++)
        {
            nav.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100f/3));
            int index=i;
            var button=new Button { Dock=DockStyle.Fill, FlatStyle=FlatStyle.Flat, Text=titles[i], AccessibleName=titles[i],
                Margin=new Padding(i==0?0:4,0,i==2?0:4,0), UseVisualStyleBackColor=false, Cursor=Cursors.Hand };
            button.FlatAppearance.BorderSize=0;
            bool hovering=false;
            button.MouseEnter+=delegate { hovering=true; button.Invalidate(); };
            button.MouseLeave+=delegate { hovering=false; button.Invalidate(); };
            button.Paint += delegate(object sender, PaintEventArgs e) {
                var r=button.ClientRectangle; bool active=selectedTab==index;
                Color bg=active ? (darkTheme?Color.FromArgb(58,63,74):Color.FromArgb(225,231,242)) : ThemeSurface;
                e.Graphics.Clear(hovering?ControlPaint.Light(bg,0.12f):bg);
                Color accent=Color.FromArgb(212,138,103);
                DrawSectionIcon(e.Graphics,index,r.Width/2-11,4,active?accent:ThemeMuted);
                TextRenderer.DrawText(e.Graphics,titles[index],Font,new Rectangle(0,25,r.Width,24),ThemeInk,TextFormatFlags.HorizontalCenter|TextFormatFlags.VerticalCenter);
                if(active) using(var brush=new SolidBrush(accent)) e.Graphics.FillRectangle(brush,12,r.Bottom-3,r.Width-24,3);
                if(button.Focused) ControlPaint.DrawFocusRectangle(e.Graphics,Rectangle.Inflate(r,-5,-5));
            };
            button.Click += delegate { SelectTab(index,true); };
            button.SizeChanged += delegate { RoundControl(button,7); };
            tabButtons[i]=button; nav.Controls.Add(button,i,0); tips.SetToolTip(button,titles[i]);
        }
        root.Controls.Add(nav,0,1);
        var host=new Panel { Dock=DockStyle.Fill, Margin=Padding.Empty };
        root.Controls.Add(host,0,2);
        var stacks=new FlowLayoutPanel[3];
        for(int i=0;i<3;i++)
        {
            pages[i]=new Panel { Dock=DockStyle.Fill, Margin=Padding.Empty };
            stacks[i]=new FlowLayoutPanel { Dock=DockStyle.Fill, FlowDirection=FlowDirection.TopDown, WrapContents=false, AutoScroll=true, Margin=Padding.Empty };
            pages[i].Controls.Add(stacks[i]); host.Controls.Add(pages[i]);
        }
        var game=NewTabGrid(5); macroGrid=game; var clay=NewTabGrid(5); clayGrid=clay; var navigation=NewTabGrid(4); var teleport=NewTabGrid(2); var behavior=NewTabGrid(3); var appearance=NewTabGrid(4);
        var groups=new[]{game,clay,navigation,teleport,behavior,appearance};
        int[] groupPage={0,1,1,1,2,2};
        for(int i=0;i<groups.Length;i++)
        {
            var g=groups[i]; var stack=stacks[groupPage[i]];
            g.Dock=DockStyle.None; g.MinimumSize=new Size(680,0); g.Width=680; stack.Controls.Add(g);
            stack.SizeChanged += delegate { if(stack.ClientSize.Width>0) { int width=stack.ClientSize.Width; g.MinimumSize=new Size(width,0); g.MaximumSize=new Size(width,0); g.Width=width; } };
        }
        var controls=new System.Collections.Generic.List<Control>(); foreach(Control c in old.Controls) controls.Add(c);
        foreach(Control c in controls)
        {
            int row=old.GetRow(c), col=old.GetColumn(c), span=old.GetColumnSpan(c), dest;
            TableLayoutPanel g;
            old.Controls.Remove(c);
            if((row==1||row==6||row==14)&&col==0) { c.Dispose(); continue; }
            if(row<=5) { g=game; dest=row-1; }
            else if(row<=10) { g=clay; dest=row-6; }
            else if(row==11||row==13) { g=navigation; dest=row==11?1:2; }
            else if(row==12) { c.Dispose(); AddTeleportRows(teleport); continue; }
            else if(row<=16) { g=behavior; dest=row-14; }
            else { g=appearance; dest=row-17; }
            c.Margin=new Padding(3,1,3,1);
            if(c is ToggleSwitch) c.Height=31;
            g.Controls.Add(c,col,dest); g.SetColumnSpan(c,span);
        }
        AddGroupHeading(game,0,"Макроси",0,3);
        AddGroupHeading(clay,3,"Копаене и ресурси",0,4);
        AddGroupHeading(navigation,4,"Навигация и осветление",0,4);
        var orders=NewTabGrid(2); orders.Dock=DockStyle.None; orders.MinimumSize=new Size(680,0); orders.Width=680;
        stacks[1].Controls.Add(orders);
        var orderStack=stacks[1];
        orderStack.SizeChanged += delegate { int w=orderStack.ClientSize.Width; if(w>0) { orders.MinimumSize=new Size(w,0); orders.MaximumSize=new Size(w,0); orders.Width=w; } };
        AddGroupHeading(orders,1,"Поръчки",0,4);
        AddFlagSwitch(orders,orderProgressOption,"order-progress.disabled",0,1,4,500,true);

        digModGroups.Add(clay); digModGroups.Add(navigation); digModGroups.Add(teleport); digModGroups.Add(orders);
        oxyGroup=NewTabGrid(5);
        oxyGroup.Dock=DockStyle.None;
        oxyGroup.MinimumSize=new Size(680,0);
        oxyGroup.Width=680;
        orderStack.Controls.Add(oxyGroup);
        orderStack.SizeChanged += delegate { if(orderStack.ClientSize.Width>0) oxyGroup.Width=orderStack.ClientSize.Width; };
        AddGroupHeading(oxyGroup,3,"OxyRail · Iron Ore Finder",0,4);
        AddFlagSwitch(oxyGroup,new ToggleSwitch("Жълт контур на желязната руда"),"iron-ore-finder.enabled",0,1,4,560);
        AddFlagSwitch(oxyGroup,new ToggleSwitch("Показвай разстоянието"),"iron-ore-distance.enabled",0,2,4,560);
        AddFlagSwitch(oxyGroup,new ToggleSwitch("Видимост през препятствия"),"iron-ore-through.enabled",0,3,4,560);
        string permanentPath = Path.Combine(Path.GetDirectoryName(clayFlag), "iron-ore-permanent.enabled");
        var temporary = new AccentRadio { Text = "Временно (F8 за 10 секунди)", AutoSize = true };
        var permanent = new AccentRadio { Text = "Постоянно", AutoSize = true };
        var modes = new FlowLayoutPanel { AutoSize = true, WrapContents = false };
        modes.Controls.Add(temporary);
        modes.Controls.Add(permanent);
        oxyGroup.Controls.Add(modes, 0, 4);
        oxyGroup.SetColumnSpan(modes, 4);
        permanent.Checked = File.Exists(permanentPath);
        temporary.Checked = !permanent.Checked;
        EventHandler saveMode = delegate
        {
            try
            {
                if (permanent.Checked)
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(permanentPath));
                    File.WriteAllText(permanentPath, "");
                }
                else if (File.Exists(permanentPath)) File.Delete(permanentPath);
                ShowSaved();
                return;
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            permanent.Checked = File.Exists(permanentPath);
            temporary.Checked = !permanent.Checked;
            status.Text = "Режимът не може да се запази.";
        };
        temporary.Click += saveMode;
        permanent.Click += saveMode;
        bwlGroup=NewTabGrid(8); bwlGroup.Dock=DockStyle.None; bwlGroup.MinimumSize=new Size(680,0); bwlGroup.Width=680;
        stacks[1].Controls.Add(bwlGroup);
        orderStack.SizeChanged += delegate { int w=orderStack.ClientSize.Width; if(w>0) { bwlGroup.MinimumSize=new Size(w,0); bwlGroup.MaximumSize=new Size(w,0); bwlGroup.Width=w; } };
        AddGroupHeading(bwlGroup,3,"Космически китове",0,4);
        whaleProtection.Width=580; whaleProtection.Height=34; whaleProtection.Click+=delegate { ChangeWhaleProtection(); };
        bwlGroup.Controls.Add(whaleProtection,0,1); bwlGroup.SetColumnSpan(whaleProtection,4);
        bwlGroup.Controls.Add(whaleStatus,0,2); bwlGroup.SetColumnSpan(whaleStatus,4);
        installWhalePlugin=StyledButton("Инсталирай мода",false); installWhalePlugin.Anchor=AnchorStyles.Left;
        installWhalePlugin.Click+=delegate { InstallWhalePlugin(); };
        bwlGroup.Controls.Add(installWhalePlugin,0,3); bwlGroup.SetColumnSpan(installWhalePlugin,4);
        tips.SetToolTip(whaleProtection,"Изключва разрушенията от китове. Не променя щитовете, туториала или производството. Изисква затворена игра.");
        AddGroupHeading(bwlGroup,3,"Toxic Sludge",4,4);
        toxicProtection.Width=580; toxicProtection.Height=34; toxicProtection.Click+=delegate { ChangeToxicProtection(); };
        bwlGroup.Controls.Add(toxicProtection,0,5); bwlGroup.SetColumnSpan(toxicProtection,4);
        bwlGroup.Controls.Add(toxicStatus,0,6); bwlGroup.SetColumnSpan(toxicStatus,4);
        installToxicPlugin=StyledButton("Инсталирай Toxic Sludge мода",false); installToxicPlugin.Anchor=AnchorStyles.Left;
        installToxicPlugin.AutoSize=true;
        installToxicPlugin.Click+=delegate { InstallToxicPlugin(); };
        bwlGroup.Controls.Add(installToxicPlugin,0,7); bwlGroup.SetColumnSpan(installToxicPlugin,4);
        tips.SetToolTip(toxicProtection,"Блокира нов Toxic Sludge от замърсяване след Decontamination. Не премахва съществуващия. Изисква затворена игра.");
        AddGroupHeading(teleport,5,"Телепорт",0,4);
        AddGroupHeading(behavior,1,"Поведение",0,4);
        AddGroupHeading(appearance,2,"Външен вид",0,4);
        Controls.Add(root); old.Dispose();
        int last=0, saved;
        try { if(File.Exists(TabPath)&&int.TryParse(File.ReadAllText(TabPath),out saved)&&saved>=0&&saved<3) last=saved; }
        catch(IOException) {} catch(UnauthorizedAccessException) {}
        SelectTab(last,false); ApplyProfileUI();
    }

    void AddTeleportRows(TableLayoutPanel g)
    {
        var stack=new FlowLayoutPanel { AutoSize=true, AutoSizeMode=AutoSizeMode.GrowAndShrink, FlowDirection=FlowDirection.TopDown, WrapContents=false, Margin=new Padding(3,0,3,0) };
        string[][] lines={new[]{"Ctrl","F9","Постави/премести база"},new[]{"Shift","F9","Постави/премести мина"},new[]{"E","","Използвай телепорт"}};
        foreach(var line in lines) {
            var r=new FlowLayoutPanel { AutoSize=true, WrapContents=false, Margin=new Padding(0,1,0,1) };
            r.Controls.Add(KeyCap(line[0]));
            if(line[1].Length>0) { r.Controls.Add(new Label { Text="+", AutoSize=true, Margin=new Padding(1,5,1,0) }); r.Controls.Add(KeyCap(line[1])); }
            r.Controls.Add(new Label { Text=line[2], AutoSize=true, Margin=new Padding(8,5,0,0) }); stack.Controls.Add(r);
        }
        g.Controls.Add(stack,0,1); g.SetColumnSpan(stack,4);
    }
    Label KeyCap(string text) {
        return new Label { Text=text, AutoSize=false, Size=new Size(Math.Max(32,TextRenderer.MeasureText(text,Font).Width+10),24), TextAlign=ContentAlignment.MiddleCenter, Tag="keycap", BorderStyle=BorderStyle.FixedSingle, Margin=new Padding(1,0,1,0) };
    }
    void ShowSaved() {
        if(!uiReady) return;
        saveNotice.Stop(); status.Text="✓  Настройките са запазени";
        status.ForeColor=darkTheme?Color.FromArgb(116,209,149):Color.FromArgb(28,125,65); saveNotice.Start();
    }
    void AddGroupHeading(TableLayoutPanel g,int kind,string title,int row,int span)
    {
        var line=new Panel { Height=27, MinimumSize=new Size(0,27), Dock=DockStyle.Fill, Margin=new Padding(3,0,3,3), AccessibleName=title };
        line.Paint += delegate(object sender,PaintEventArgs e) {
            DrawSectionIcon(e.Graphics,kind,0,2,Color.FromArgb(212,138,103));
            using(var f=new Font(Font,FontStyle.Bold)) TextRenderer.DrawText(e.Graphics,title,f,new Rectangle(30,0,line.Width-30,line.Height),ThemeInk,TextFormatFlags.VerticalCenter|TextFormatFlags.Left);
        };
        g.Controls.Add(line,0,row); g.SetColumnSpan(line,span);
    }

    void SetupAutoSave()
    {
        foreach (DarkChoice c in modifiers) if (c != null) c.SelectedIndexChanged += delegate { AutoSave(); };
        foreach (NumericUpDown n in intervalFields) { n.ValueChanged += delegate { AutoSave(); }; }
        rightClickOption.CheckedChanged += delegate { AutoSave(); };
        tips.SetToolTip(clayOption,"Включва филтъра за глина. Допълнителните опции са достъпни само когато филтърът е включен.");
        tips.SetToolTip(dirtOption,"Разрешава събиране и на пръст.");
        tips.SetToolTip(goldOption,"Разрешава събиране на торби със злато.");
        tips.SetToolTip(luckyOption,"Разрешава събиране на Lucky Box.");
        tips.SetToolTip(breakAllOption,"Чупи всички блокове, но събира само разрешените ресурси.");
        tips.SetToolTip(blueprintHint,"Показва посока и координати на най-близкия чертеж.");
        tips.SetToolTip(backpackLamp,"Осветява героя, когато носиш лампа в раницата.");
        tips.SetToolTip(legendPosition,"Избира къде да се вижда индикаторът.");
        tips.SetToolTip(legendNormal,"Показва координати и клавишни комбинации.");
        tips.SetToolTip(legendSmall,"Показва само цветния индикатор.");
        tips.SetToolTip(legendOutside,"Оставя индикатора видим и когато DIG не е на фокус.");
        tips.SetToolTip(orderProgressOption,"Отчита готовите изделия в раницата, сандъците и касите. Не изпълнява поръчките автоматично.");
        tips.SetToolTip(rightClickOption,"Десен клик спира работещия макрос.");
        foreach (DarkChoice c in modifiers) if (c != null) tips.SetToolTip(c,"Избира допълнителен клавиш към комбинацията.");
        foreach (Button k in keys) if (k != null) tips.SetToolTip(k,"Натисни и избери нов клавиш. Промяната се запазва автоматично.");
        foreach (NumericUpDown n in intervalFields) tips.SetToolTip(n,"Интервал между натисканията в милисекунди.");
        tips.SetToolTip(launchGame,"Стартира избраната игра.");
    }

    void AutoSave()
    {
        if (!uiReady || saving) return;
        saving=true;
        try
        {
            if (!SaveSettings())
            {
                for(int i=0;i<shortcuts.Length;i++) if (modifiers[i]!=null)
                {
                    selectedKeys[i]=shortcuts[i]&255;
                    modifiers[i].SelectedIndex=(shortcuts[i]>>8)-1;
                    keys[i].Text=KeyName(selectedKeys[i]);
                }
                for(int i=0;i<intervalFields.Length;i++) intervalFields[i].Value=intervals[i];
                rightClickOption.Checked=stopOnRightClick;
                status.Text="Промяната не е запазена.";
            }
        }
        finally { saving=false; }
    }

    void SetupTray()
    {
        tray.Icon=appIcon ?? SystemIcons.Application;
        tray.Text="GameMacro 1.4.0";
        var menu=new ContextMenuStrip();
        menu.Items.Add("Отвори GameMacro",null,delegate { RestoreFromTray(); });
        menu.Items.Add("Изход",null,delegate { Close(); });
        tray.ContextMenuStrip=menu; ThemeTray();
        tray.DoubleClick += delegate { RestoreFromTray(); };
        Resize += delegate {
            if (WindowState==FormWindowState.Minimized)
            {
                CancelCapture();
                tray.Visible=true;
                ShowInTaskbar=false;
                Hide();
            }
        };
    }

    void RestoreFromTray()
    {
        ShowInTaskbar=true; Show(); WindowState=FormWindowState.Normal; Activate(); tray.Visible=false;
    }

    void AddFlagSwitch(TableLayoutPanel grid, CheckBox option, string filename, int column, int row, int span, int width, bool inverted = false)
    {
        string path = Path.Combine(Path.GetDirectoryName(clayFlag), filename);
        option.Width = width;
        option.Anchor = AnchorStyles.Left;
        option.Checked = File.Exists(path) != inverted;
        option.Click += delegate
        {
            try
            {
                if (option.Checked != inverted)
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(path));
                    File.WriteAllText(path, "");
                }
                else File.Delete(path);
                ShowSaved();
            }
            catch (IOException) { option.Checked = File.Exists(path) != inverted; status.Text = "Промяната не може да се запази."; }
            catch (UnauthorizedAccessException) { option.Checked = File.Exists(path) != inverted; status.Text = "Промяната не може да се запази."; }
        };
        grid.Controls.Add(option, column, row);
        grid.SetColumnSpan(option, span);
    }

    static Button StyledButton(string text, bool primary)
    {
        var button = new Button { Text = text, AutoSize = true, FlatStyle = FlatStyle.Flat,
            BackColor = primary ? Color.FromArgb(137, 174, 253) : Surface,
            ForeColor = primary ? Color.FromArgb(20, 29, 49) : Ink, MinimumSize = new Size(0, 32),
            Padding = new Padding(7, 0, 7, 0), UseVisualStyleBackColor = false };
        button.FlatAppearance.BorderColor = primary ? button.BackColor : Border;
        button.FlatAppearance.MouseOverBackColor = primary ? Color.FromArgb(162, 192, 255) : Border;
        return button;
    }

    static void AddSection(TableLayoutPanel grid, string title, int row)
    {
        grid.Controls.Add(new Label { Text = title, AutoSize = true, Margin = new Padding(3, 9, 3, 3) }, 0, row);
    }

    void LoadSettings()
    {
        try
        {
            if (!File.Exists(settingsPath))
                return;
            string[] lines = File.ReadAllLines(settingsPath);
            if (lines.Length < OriginalShortcutCount)
                return;
            var values = new int[OriginalShortcutCount];
            for (int i = 0; i < values.Length; i++)
            {
                int value = int.Parse(lines[i]);
                values[i] = value >= 0 && value < 96 ? Encode(0x70 + value % 12, value / 12) : value;
            }
            for (int i = 0; i < values.Length; i++)
                if (values[i] < 256 || values[i] >= 2304 || (values[i] & 255) == 0 || Array.IndexOf(values, values[i]) != i)
                    return;
            Array.Copy(values, shortcuts, OriginalShortcutCount - 1);
            for (int i = 0; i < OriginalIntervalCount && i + values.Length < lines.Length; i++)
            {
                int interval;
                if (int.TryParse(lines[i + values.Length], out interval) &&
                    interval >= MinimumInterval && interval <= MaximumInterval)
                    intervals[i] = interval;
            }
            int flagIndex = OriginalShortcutCount + OriginalIntervalCount;
            stopOnRightClick = lines.Length > flagIndex && lines[flagIndex] == "1";
            if (lines.Length > flagIndex + 1)
                selectedGameProcess = gameProcess = lines[flagIndex + 1].Trim();

            int holdShortcut;
            if (lines.Length > flagIndex + 2 && int.TryParse(lines[flagIndex + 2], out holdShortcut) &&
                holdShortcut >= 256 && holdShortcut < 2304 && (holdShortcut & 255) != 0 &&
                Array.IndexOf(shortcuts, holdShortcut, 0, HoldShortcutIndex) < 0)
                shortcuts[HoldShortcutIndex] = holdShortcut;


            int holdInterval;
            if (lines.Length > flagIndex + 3 && int.TryParse(lines[flagIndex + 3], out holdInterval) &&
                holdInterval >= MinimumInterval && holdInterval <= MaximumInterval)
                intervals[HoldIntervalIndex] = holdInterval;

            int clayShortcut;
            if (lines.Length > flagIndex + 4 && int.TryParse(lines[flagIndex + 4], out clayShortcut) &&
                clayShortcut >= 256 && clayShortcut < 2304 && (clayShortcut & 255) != 0)
                shortcuts[ClayShortcutIndex] = clayShortcut;
            if (lines.Length > flagIndex + 5)
                selectedGameExecutable = lines[flagIndex + 5];
            int blueprintShortcut;
            if (lines.Length > flagIndex + 6 && int.TryParse(lines[flagIndex + 6], out blueprintShortcut) &&
                blueprintShortcut >= 256 && blueprintShortcut < 2304 && (blueprintShortcut & 255) != 0 &&
                !BlueprintReserved(blueprintShortcut & 255))
                shortcuts[BlueprintShortcutIndex] = blueprintShortcut;
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
        catch (FormatException) { }
        catch (OverflowException) { }
        finally
        {
            for (int i = 0; i < shortcuts.Length; i++)
            {
                if (i + 1 == ExitAction)
                    continue;
                if (shortcuts[i] != ExitShortcut && Array.IndexOf(shortcuts, shortcuts[i], 0, i) < 0)
                    continue;
                int replacement = 0x174;
                while (Array.IndexOf(shortcuts, replacement) >= 0 ||
                    (i == BlueprintShortcutIndex && BlueprintReserved(replacement & 255)))
                    replacement++;
                shortcuts[i] = replacement;
            }
        }
    }

    bool SaveSettings()
    {
        var choices = new int[shortcuts.Length];
        for (int i = 0; i < choices.Length; i++)
        {
            if (i + 1 == ExitAction)
            {
                choices[i] = ExitShortcut;
                continue;
            }
            int modifier = modifiers[i].SelectedIndex;
            if ((modifier & ModifierBit(selectedKeys[i])) != 0)
            {
                MessageBox.Show(this, "Основният клавиш вече е избран като модификатор.", Text);
                return false;
            }
            choices[i] = Encode(selectedKeys[i], modifier);
            if (i == BlueprintShortcutIndex && BlueprintReserved(selectedKeys[i]))
            {
                MessageBox.Show(this, "За Blueprint избери клавиш, различен от F9, E и самостоятелен модификатор. F9 и E се използват от телепорта и макроса.", Text);
                return false;
            }
            if (choices[i] == ExitShortcut)
            {
                MessageBox.Show(this, "F11 е запазен за изход от програмата.", Text);
                return false;
            }
            if (Array.IndexOf(choices, choices[i], 0, i) >= 0)
            {
                MessageBox.Show(this, "Избери различна комбинация за всяко действие.", Text);
                return false;
            }
        }

        var newIntervals = Array.ConvertAll(intervalFields, field => (int)field.Value);
        var settings = new string[OriginalShortcutCount + OriginalIntervalCount + 7];
        // Keep the original settings in place so existing files still load.
        for (int i = 0; i < OriginalShortcutCount; i++)
            settings[i] = choices[i].ToString();
        for (int i = 0; i < OriginalIntervalCount; i++)
            settings[OriginalShortcutCount + i] = newIntervals[i].ToString();
        int flagIndex = OriginalShortcutCount + OriginalIntervalCount;
        settings[flagIndex] = rightClickOption.Checked ? "1" : "0";
        settings[flagIndex + 1] = selectedGameProcess;
        settings[flagIndex + 2] = choices[HoldShortcutIndex].ToString();
        settings[flagIndex + 3] = newIntervals[HoldIntervalIndex].ToString();
        settings[flagIndex + 4] = choices[ClayShortcutIndex].ToString();
        settings[flagIndex + 5] = selectedGameExecutable;
        settings[flagIndex + 6] = choices[BlueprintShortcutIndex].ToString();

        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(settingsPath));
            string temporary = settingsPath + ".tmp";
            File.WriteAllLines(temporary, settings);
            if (File.Exists(settingsPath))
                File.Replace(temporary, settingsPath, null);
            else
                File.Move(temporary, settingsPath);
        }
        catch (Exception error)
        {
            if (!(error is IOException) && !(error is UnauthorizedAccessException))
                throw;
            MessageBox.Show(this, "Настройките не могат да се запазят.\n" + error.Message, Text);
            return false;
        }

        choices.CopyTo(shortcuts, 0);
        newIntervals.CopyTo(intervals, 0);
        stopOnRightClick = rightClickOption.Checked;
        gameProcess = selectedGameProcess;
        RefreshLegend();
        ShowSaved();
        return true;
    }

    void SetClayOnly(bool enabled)
    {
        try
        {
            if (enabled)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(clayFlag));
                File.WriteAllText(clayFlag, "");
            }
            else
                File.Delete(clayFlag);
            clayOnly = enabled;
            ShowSaved();
        }
        catch (IOException) { status.Text = "Промяната не може да се запази."; }
        catch (UnauthorizedAccessException) { status.Text = "Промяната не може да се запази."; }
        clayOption.Checked = clayOnly;
        UpdateClayStyle();
    }

    void SetDirtOption(bool enabled)
    {
        try
        {
            if (enabled)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(DirtFlag));
                File.WriteAllText(DirtFlag, "");
            }
            else
                File.Delete(DirtFlag);
            includeDirt = enabled;
            ShowSaved();
        }
        catch (IOException) { status.Text = "Промяната не може да се запази."; }
        catch (UnauthorizedAccessException) { status.Text = "Промяната не може да се запази."; }
        dirtOption.Checked = includeDirt;
    }

    Color ThemeCanvas { get { return darkTheme ? Canvas : Color.FromArgb(243, 245, 249); } }
    Color ThemeSurface { get { return darkTheme ? Surface : Color.White; } }
    Color ThemeInk { get { return darkTheme ? Ink : Color.FromArgb(27, 35, 48); } }
    Color ThemeMuted { get { return darkTheme ? MutedInk : Color.FromArgb(76, 87, 105); } }
    Color ThemeBorder { get { return darkTheme ? Border : Color.FromArgb(174, 184, 201); } }

    static bool ReadWindowsTheme()
    {
        try {
            using (var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize"))
                return key != null && Convert.ToInt32(key.GetValue("AppsUseLightTheme", 1)) == 0;
        } catch { return false; }
    }

    void ApplyTitleTheme()
    {
        if (!IsHandleCreated) return;
        int value = darkTheme ? 1 : 0;
        try { if (DwmSetWindowAttribute(Handle,20,ref value,4) != 0) DwmSetWindowAttribute(Handle,19,ref value,4); }
        catch (DllNotFoundException) { } catch (EntryPointNotFoundException) { }
    }

    void RefreshWindowsTheme()
    {
        bool next=ReadWindowsTheme();
        if(next==darkTheme) return;
        darkTheme=next;
        ApplyTitleTheme(); ApplyTheme(this); RefreshTabButtons(); UpdateClayStyle();
        if(status.Text=="✓  Настройките са запазени") status.ForeColor=darkTheme?Color.FromArgb(116,209,149):Color.FromArgb(28,125,65);
        UpdateIndicator(Native.GetForegroundWindow());
        ThemeTray();
    }

    void ThemeTray()
    {
        var menu=tray.ContextMenuStrip;
        if(menu==null) return;
        menu.BackColor=ThemeSurface; menu.ForeColor=ThemeInk;
        foreach(ToolStripItem item in menu.Items) { item.BackColor=ThemeSurface; item.ForeColor=ThemeInk; }
    }

    void ApplyTheme(Control control)
    {
        bool inCard = false;
        for(Control parent=control;parent!=null;parent=parent.Parent) if(Equals(parent.Tag,"card")) { inCard=true; break; }
        bool surface = inCard || control == themeHeader || control is Button || control is DarkChoice ||
            control is NumericUpDown || Equals(control.Tag, "surface");
        control.BackColor = Equals(control.Tag,"keycap") || control is DarkChoice ? (darkTheme?Color.FromArgb(48,52,62):Color.FromArgb(232,236,243)) : surface ? ThemeSurface : ThemeCanvas;
        if (control.Parent == themeHeader)
            control.BackColor = ThemeSurface;
        control.ForeColor = Equals(control.Tag, "muted") ? ThemeMuted : ThemeInk;

        var button = control as Button;
        if (button != null)
        {
            button.FlatAppearance.BorderColor = ThemeBorder;
            button.FlatAppearance.MouseOverBackColor = darkTheme ? Border : Color.FromArgb(225, 231, 243);
        }

        foreach (Control child in control.Controls)
            ApplyTheme(child);
        control.Invalidate();
    }

    void UpdateClayStyle()
    {
        clayOption.BackColor=ThemeSurface; clayOption.ForeColor=ThemeInk;
        dirtOption.Enabled=goldOption.Enabled=luckyOption.Enabled=breakAllOption.Enabled=clayOnly;
        if(clayGrid!=null) clayGrid.SuspendLayout();
        foreach(var option in new[]{dirtOption,goldOption,luckyOption,breakAllOption}) option.Visible=clayOnly;
        if(clayGrid!=null) {
            for(int i=2;i<=4;i++) { clayGrid.RowStyles[i].SizeType=clayOnly?SizeType.AutoSize:SizeType.Absolute; clayGrid.RowStyles[i].Height=0; }
            clayGrid.ResumeLayout(true); clayGrid.PerformLayout();
        }
        clayOption.Invalidate();
    }

    bool IsDigSelected()
    {
        return string.Equals(selectedGameProcess, "Dig", StringComparison.OrdinalIgnoreCase);
    }

    void UpdateGameLabel()
    {
        gameLabel.Text = selectedGameProcess.Length == 0 ? "Няма избрана игра" :
            IsDigSelected() ? "DIG" : IsBwlSelected() ? "Before We Leave" : IsOxySelected() ? "OxyRail" : selectedGameProcess;
        launchGame.Enabled = selectedGameProcess.Length != 0;
    }

    void LaunchSelectedGame()
    {
        try
        {
            if (IsDigSelected())
                Process.Start(new ProcessStartInfo("steam://rungameid/3548510") { UseShellExecute = true });
            else if (IsOxySelected())
                Process.Start(new ProcessStartInfo("steam://rungameid/3907790") { UseShellExecute = true });
            else if (IsBwlSelected()) {
                string exe=ResolveBwlExecutable();
                if(exe.Length==0) { status.Text="Инсталирай мода или добави работещата игра за запис на пътя."; return; }
                Process.Start(new ProcessStartInfo(exe) { WorkingDirectory=Path.GetDirectoryName(exe),UseShellExecute=true });
            }
            else if (File.Exists(selectedGameExecutable))
                Process.Start(new ProcessStartInfo(selectedGameExecutable) {
                    WorkingDirectory = Path.GetDirectoryName(selectedGameExecutable), UseShellExecute = true
                });
            else
            {
                status.Text = "Избери играта отново, за да запишеш пътя до нея.";
                return;
            }
            status.Text = "Подадена е заявка за стартиране.";
        }
        catch (System.ComponentModel.Win32Exception e)
        {
            status.Text = "Играта не може да се стартира. " + e.Message;
        }
        catch (InvalidOperationException e)
        {
            status.Text = "Играта не може да се стартира. " + e.Message;
        }
    }

    string WindowExecutable(IntPtr window)
    {
        int processId;
        if (Native.GetWindowThreadProcessId(window, out processId) == 0)
            return "";
        try
        {
            using (var process = Process.GetProcessById(processId))
            {
                var module = process.MainModule;
                return module == null ? "" : module.FileName;
            }
        }
        catch (ArgumentException) { return ""; }
        catch (InvalidOperationException) { return ""; }
        catch (System.ComponentModel.Win32Exception) { return ""; }
        catch (NotSupportedException) { return ""; }
    }

    string WindowProcessName(IntPtr window)
    {
        int processId;
        if (window == IntPtr.Zero || Native.GetWindowThreadProcessId(window, out processId) == 0 ||
            processId == 0 || processId == ownProcessId)
            return "";

        try
        {
            using (var process = Process.GetProcessById(processId))
                return process.ProcessName;
        }
        catch (ArgumentException) { return ""; }
        catch (InvalidOperationException) { return ""; }
        catch (System.ComponentModel.Win32Exception) { return ""; }
    }

    static bool BlueprintReserved(int key)
    {
        return key == 0x78 || key == 0x45 || ModifierBit(key) != 0;
    }

    static string ShortcutName(int shortcut)
    {
        int modifier = (shortcut >> 8) - 1;
        return (modifier == 0 ? "" : Modifiers[modifier] + " + ") + KeyName(shortcut & 255);
    }

    long nextCoordinatesRead;
    int lastCoordinatesPid;
    void RefreshCoordinates(IntPtr foreground, bool gameFocused)
    {
        if (!IsDigSelected())
        {
            indicator.SetCoordinates("");
            lastCoordinatesPid = 0;
            return;
        }
        const string unavailable = "X: —   Y: —   Z: —";
        int pid;
        if (!gameFocused || Native.GetWindowThreadProcessId(foreground, out pid) == 0 || pid <= 0)
        {
            indicator.SetCoordinates(unavailable);
            lastCoordinatesPid = 0;
            return;
        }
        long now = clock.ElapsedMilliseconds;
        if (pid == lastCoordinatesPid && now < nextCoordinatesRead) return;
        lastCoordinatesPid = pid;
        nextCoordinatesRead = now + 250;
        string display = unavailable;
        try
        {
            string path = Path.Combine(Path.GetDirectoryName(settingsPath), "coordinates-" + pid + ".txt");
            using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            using (var reader = new StreamReader(stream))
            {
                string[] fields = reader.ReadToEnd().Split('|');
                long ticks;
                int x, y, z;
                if (fields.Length == 4 && long.TryParse(fields[0], out ticks) &&
                    ticks > 0 && ticks <= DateTime.MaxValue.Ticks &&
                    int.TryParse(fields[1], out x) && int.TryParse(fields[2], out y) && int.TryParse(fields[3], out z))
                {
                    long age = DateTime.UtcNow.Ticks - ticks;
                    if (age >= 0 && age <= TimeSpan.TicksPerSecond * 2)
                        display = "X: " + x + "   Y: " + y + "   Z: " + z;
                }
            }
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
        indicator.SetCoordinates(display);
    }

    string legendSignature;
    void RefreshLegend()
    {
        string signature = string.Join(",", Array.ConvertAll(shortcuts, x => x.ToString())) + ":" + IsDigSelected() + ":" + blueprintHint.Checked;
        if (signature == legendSignature) return;
        legendSignature = signature;
        var lines = new System.Collections.Generic.List<string>();
        lines.Add(ShortcutName(shortcuts[0]) + (IsDigSelected()?" — Ляв бутон + E":" — Само ляв бутон"));
        if (IsDigSelected())
        {
            lines.Add(ShortcutName(shortcuts[1]) + " — Само E");
            lines.Add(ShortcutName(shortcuts[HoldShortcutIndex]) + " — Докато държа");
            lines.Add(ShortcutName(shortcuts[ClayShortcutIndex]) + " — Само Clay");
            lines.Add(ShortcutName(shortcuts[BlueprintShortcutIndex]) + " — Blueprint" + (blueprintHint.Checked ? "" : " (изкл.)"));
            lines.Add("Ctrl + F9 — Постави/премести база");
            lines.Add("Shift + F9 — Постави/премести мина");
            lines.Add("E — Използвай телепорт");
        }
        lines.Add("F11 — Изход");
        indicator.SetLegend(lines.ToArray());
    }

    static int Encode(int key, int modifiers)
    {
        return ((modifiers + 1) << 8) | key;
    }

    static string KeyName(int key)
    {
        return Enum.IsDefined(typeof(Keys), key) ? ((Keys)key).ToString() : "VK " + key.ToString("X2");
    }

    static int ModifierBit(int key)
    {
        if (key == 0x11 || key == 0xA2 || key == 0xA3) return 1;
        if (key == 0x12 || key == 0xA4 || key == 0xA5) return 2;
        if (key == 0x10 || key == 0xA0 || key == 0xA1) return 4;
        return 0;
    }

    void CancelCapture()
    {
        if (captureIndex < 0)
            return;
        keys[captureIndex].Text = KeyName(selectedKeys[captureIndex]);
        captureIndex = -1;
        capturedKey = 0;
    }

    int HeldModifiers()
    {
        return (heldKeys[0xA2] || heldKeys[0xA3] || heldKeys[0x11] ? 1 : 0)
             | (heldKeys[0xA4] || heldKeys[0xA5] || heldKeys[0x12] ? 2 : 0)
             | (heldKeys[0xA0] || heldKeys[0xA1] || heldKeys[0x10] ? 4 : 0);
    }

    bool HoldShortcutIsDown()
    {
        int shortcut = shortcuts[HoldShortcutIndex];
        int requiredModifiers = (shortcut >> 8) - 1;
        return heldKeys[shortcut & 255] && (HeldModifiers() & requiredModifiers) == requiredModifiers;
    }

    IntPtr ReadKeyboard(int code, IntPtr message, IntPtr data)
    {
        // Ignore injected input so the macro can itself be assigned to E.
        if (code >= 0 && (Marshal.ReadInt32(data, 8) & 0x10) == 0)
        {
            int key = Marshal.ReadInt32(data);
            if (key > 0 && key < heldKeys.Length)
            {
                bool down = (Marshal.ReadInt32(data, 8) & 0x80) == 0;
                bool pressed = down && !heldKeys[key];
                heldKeys[key] = down;
                if (!down && (mode == HoldMode || requested == HoldMode) && !HoldShortcutIsDown())
                {
                    holdReleased = mode == HoldMode;
                    if (requested == HoldMode)
                        requested = 0;
                }
                if (key == swallowedKey)
                {
                    if (!down)
                        swallowedKey = 0;
                    return new IntPtr(1);
                }

                IntPtr foreground = Native.GetForegroundWindow();
                if (pressed && captureIndex >= 0 && capturedKey == 0 && foreground == Handle)
                {
                    capturedKey = swallowedKey = key;
                    return new IntPtr(1);
                }

                if (pressed)
                {
                    int chord = Encode(key, HeldModifiers() & ~ModifierBit(key));
                    int action = Array.IndexOf(shortcuts, chord);
                    if (action >= 0 && action + 1 != BlueprintAction && (foreground != Handle || action + 1 == ExitAction))
                    {
                        requested = action + 1;
                        requestedWindow = foreground;
                    }
                }
            }
        }
        return Native.CallNextHookEx(keyboardHook, code, message, data);
    }

    void Poll()
    {
        IntPtr foreground = Native.GetForegroundWindow();

        bool lostFocus = mode != 0 && foreground != target;
        if (lostFocus || (mode == HoldMode && holdReleased))
            ChangeMode(0, foreground);
        holdReleased = false;

        if (captureIndex >= 0 && capturedKey != 0)
        {
            selectedKeys[captureIndex] = capturedKey;
            CancelCapture();
            AutoSave();
        }

        if (selectGameAt != 0 && clock.ElapsedMilliseconds >= selectGameAt)
        {
            selectGameAt = 0;
            requested = 0;
            string processName = WindowProcessName(foreground);
            if (processName.Length == 0)
                status.Text = "Превключи към прозореца на играта и опитай пак.";
            else
            {
                selectedGameProcess = processName;
                selectedGameExecutable = WindowExecutable(foreground);
                gameProcess=selectedGameProcess;
                string name=string.Equals(processName,"Dig",StringComparison.OrdinalIgnoreCase)?"DIG":IsBwlProcess(processName)?"Before We Leave":IsOxySelected()?"OxyRail":processName;
                if(!HasMods()) {
                    var existing=profiles.Find(x=>string.Equals(x[1],processName,StringComparison.OrdinalIgnoreCase));
                    using(var dialog=new Form { Text="Име на играта", Width=390, Height=145, StartPosition=FormStartPosition.CenterParent, FormBorderStyle=FormBorderStyle.FixedDialog, MaximizeBox=false, MinimizeBox=false }) {
                        var input=new TextBox { Dock=DockStyle.Top, Text=existing==null?name:existing[0] };
                        var ok=new Button { Text="Запази", Dock=DockStyle.Bottom, DialogResult=DialogResult.OK };
                        dialog.Controls.Add(input); dialog.Controls.Add(ok); dialog.AcceptButton=ok;
                        if(dialog.ShowDialog(this)==DialogResult.OK && input.Text.Trim().Length>0) name=input.Text.Trim().Replace('\t',' ');
                        else if(existing!=null) name=existing[0];
                    }
                }
                if(IsBwlSelected()) profiles.RemoveAll(x=>IsBwlProcess(x[1]) && !string.Equals(x[1],processName,StringComparison.OrdinalIgnoreCase));
                PutProfile(name,processName,selectedGameExecutable); RefreshProfiles();
                UpdateGameLabel(); ApplyProfileUI(); AutoSave(); SaveProfiles();
            }
        }

        int action = foreground == requestedWindow ? requested : 0;
        requested = 0;
        bool rightClick = Native.Down(2);
        bool stopRequested = stopOnRightClick && rightClick && !previousRightClick && mode != 0;
        previousRightClick = rightClick;
        if (stopRequested)
            ChangeMode(0, foreground);

        UpdateIndicator(foreground);

        if (action == ExitAction && Enabled)
        {
            Close();
            return;
        }

        // Let the user edit combo boxes or dismiss owned dialogs without running a macro.
        if (Form.ActiveForm != null || !Enabled || foreground == Handle)
            return;

        if (action == ClayAction)
        {
            if (IsDigSelected() && string.Equals(WindowProcessName(foreground), "Dig", StringComparison.OrdinalIgnoreCase))
                SetClayOnly(!clayOnly);
            action = 0;
        }

        if (!IsDigSelected()) action = action == 1 ? MouseOnlyMode : 0;

        if (action != 0 && (action != HoldMode || HoldShortcutIsDown()) &&
            !lostFocus && !stopRequested && selectGameAt == 0 &&
            gameProcess.Length != 0 && string.Equals(gameProcess, WindowProcessName(foreground), StringComparison.OrdinalIgnoreCase) &&
            Native.GetForegroundWindow() == foreground)
            ChangeMode(action == mode ? 0 : action, foreground);

        long now = clock.ElapsedMilliseconds;
        if (eDown && now >= releaseAt)
        {
            Native.E(false);
            eDown = false;
        }
        if (IsDigSelected() && mode != 0 && mode != MouseOnlyMode && !eDown && now >= nextPress)
        {
            Native.E(true);
            eDown = true;
            releaseAt = now + 50;
            nextPress = now + intervals[mode == HoldMode ? HoldIntervalIndex : mode - 1];
        }
    }

    void ChangeMode(int next, IntPtr foreground)
    {
        ReleaseInputs();
        mode = next;
        target = foreground;
        if (mode == 1 || mode == HoldMode || mode == MouseOnlyMode)
            Native.Mouse(true);
        if (mode != 0 && mode != MouseOnlyMode)
            nextPress = clock.ElapsedMilliseconds + (mode == HoldMode ? 0 : intervals[mode - 1]);
        status.Text = mode == 0 ? "Макросът е спрян." : mode == 1 ? "Режим Ляв бутон + E" :
            mode == MouseOnlyMode ? "Режим Само ляв бутон" : mode == HoldMode ? "Режим Докато държа" : "Режим Само E";
    }

    void UpdateIndicator(IntPtr foreground)
    {
        if (foreground != observedForeground)
        {
            observedForeground = foreground;
            foregroundProcess = WindowProcessName(foreground);
        }

        bool gameFocused = selectedGameProcess.Length != 0 &&
            string.Equals(selectedGameProcess, foregroundProcess, StringComparison.OrdinalIgnoreCase);
        int secondsRemaining = selectGameAt == 0 ? 0 :
            (int)Math.Max(1, (selectGameAt - clock.ElapsedMilliseconds + 999) / 1000);
        if(checkedGame!=selectedGameProcess || clock.ElapsedMilliseconds>=nextGameCheck) {
            checkedGame=selectedGameProcess; nextGameCheck=clock.ElapsedMilliseconds+1000;
            bool running=false;
            if(checkedGame.Length>0) { try { var processes=Process.GetProcessesByName(checkedGame); running=processes.Length>0; foreach(var p in processes) p.Dispose(); } catch(InvalidOperationException) {} catch(System.ComponentModel.Win32Exception) {} }
            if(IsBwlSelected()) { running=BwlProcessId()>0; UpdateWhaleControls(); }
            if(gameRunning!=running) { gameRunning=running; gameDot.Invalidate(); }
        }
        string focusText = secondsRemaining > 0 ? "Избор на игра · " + secondsRemaining + " сек" :
            selectedGameProcess.Length == 0 ? "" :
            !gameFocused ? (gameRunning?"Играта работи · извън фокус":"Извън играта") : mode == 0 ? "На фокус" : mode == 2 ? "Натиска E" : mode == MouseOnlyMode ? "Задържа ляв бутон" : "Копае";
        if (gameStatus.Text != focusText)
        {
            gameStatus.Text = focusText;
        }
        Color focusColor = secondsRemaining > 0 ? (darkTheme ? Color.Gold : Color.FromArgb(128, 85, 0)) :
            gameFocused ? (darkTheme ? Color.FromArgb(137, 222, 160) : Color.FromArgb(22, 104, 58)) : ThemeMuted;
        if (gameStatus.ForeColor != focusColor)
            gameStatus.ForeColor = focusColor;
        bool show = legendPosition.SelectedIndex != 2 && (gameFocused || legendOutside.Checked || secondsRemaining > 0);
        if (!show)
        {
            if (indicator.Visible) indicator.Hide();
            return;
        }
        RefreshLegend();
        RefreshCoordinates(foreground, gameFocused);
        Rectangle bounds = Screen.FromHandle(foreground == IntPtr.Zero ? Handle : foreground).WorkingArea;
        if (gameFocused) lastGameBounds = bounds;
        else if (!lastGameBounds.IsEmpty && secondsRemaining == 0) bounds = lastGameBounds;
        indicator.UpdateDisplay(mode, gameFocused, secondsRemaining, IsDigSelected() && clayOnly && gameFocused, IsDigSelected() && includeDirt && clayOnly && gameFocused, bounds, legendPosition.SelectedIndex == 1, legendSmall.Checked);
        if (!indicator.Visible) indicator.Show();
    }

    void ReleaseInputs()
    {
        if (eDown)
        {
            Native.E(false);
            eDown = false;
        }
        if (mode == 1 || mode == HoldMode || mode == MouseOnlyMode)
            Native.Mouse(false);
    }
}

