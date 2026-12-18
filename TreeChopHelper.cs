// 杏鲍菇砍树工具
// zyyme 20261213
//
// 循环节拍： 左键 -> 点击间隔 -> 左键 -> 点击间隔 -> 左键 -> 点击间隔 -> W 按住 N 毫秒 -> 下一棵
// 回体力：   剩余体力耗尽时，先等一个点击间隔，再按 Z，等待设定时长后回满
// 体力：     从界面上的「实时体力」开始倒数，每点一次左键减 1 并写回界面，归零回体力后恢复为「体力上限」
// 鼠标：     只发点击事件，不移动光标
//
// 编译见 build.ps1

using System;
using System.Diagnostics;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

internal static class Program
{
    [STAThread]
    private static void Main()
    {
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        Application.Run(new MainForm());
    }
}

internal sealed class MainForm : Form
{
    // ---------- 键盘 / 鼠标常量 ----------
    private const int VkF10 = 0x79;
    private const int VkW   = 0x57;
    private const int VkF   = 0x46;
    private const int VkZ   = 0x5A;

    private const uint InputMouse    = 0;
    private const uint InputKeyboard = 1;
    private const uint MouseLeftDown = 0x0002;
    private const uint MouseLeftUp   = 0x0004;
    private const uint KeyEventFKeyUp    = 0x0002;
    private const uint KeyEventFScanCode = 0x0008;

    // ---------- 控件 ----------
    private TextBox _txtClick;
    private TextBox _txtWalkW;
    private TextBox _txtHoldF;
    private TextBox _txtMaxStamina;
    private TextBox _txtStamina;
    private TextBox _txtStaminaWait;
    private Button _btnToggle;
    private Label _lblStatus;
    private System.Windows.Forms.Timer _hotkeyTimer;

    // ---------- 运行状态 ----------
    private volatile bool _running;
    private Thread _worker;
    private bool _f10Down;
    private bool _warned;

    public MainForm()
    {
        Text = "杏鲍菇砍树工具";
        FormBorderStyle = FormBorderStyle.FixedSingle;
        MaximizeBox = false;
        StartPosition = FormStartPosition.CenterScreen;
        ClientSize = new Size(402, 374);
        Font = new Font("Microsoft YaHei UI", 9F, FontStyle.Regular, GraphicsUnit.Point);

        BuildUi();
        LoadDefaults();

        _hotkeyTimer = new System.Windows.Forms.Timer();
        _hotkeyTimer.Interval = 30;
        _hotkeyTimer.Tick += HotkeyTick;
        _hotkeyTimer.Start();
    }

    // ================= 界面 =================

    private void BuildUi()
    {
        Label title = new Label();
        title.Text = "F10 = 开始 / 停止（全局生效）";
        title.SetBounds(24, 14, 320, 22);
        title.Font = new Font(Font.FontFamily, 10F, FontStyle.Bold);
        Controls.Add(title);

        _txtClick       = MakeRow("点击间隔 (ms)", 50);
        _txtWalkW       = MakeRow("W 前进时长 (ms)", 86);
        _txtHoldF       = MakeRow("砍后长按 F (ms)", 122);
        _txtMaxStamina  = MakeRow("体力上限 (次)", 158);
        _txtStamina     = MakeRow("实时体力 (次)", 194);
        _txtStaminaWait = MakeRow("按 Z 后等待 (ms)", 230);

        _btnToggle = new Button();
        _btnToggle.Text = "开始 (F10)";
        _btnToggle.SetBounds(126, 276, 150, 34);
        _btnToggle.Click += delegate { Toggle(); };
        Controls.Add(_btnToggle);

        _lblStatus = new Label();
        _lblStatus.Text = "实时体力可以通过切换一次斧头看到。2格700，1格600";
        _lblStatus.SetBounds(24, 322, 354, 38);
        _lblStatus.ForeColor = Color.DimGray;
        Controls.Add(_lblStatus);
    }

    private TextBox MakeRow(string caption, int y)
    {
        Label lb = new Label();
        lb.Text = caption;
        lb.SetBounds(24, y + 4, 140, 20);
        Controls.Add(lb);

        TextBox tb = new TextBox();
        tb.SetBounds(170, y, 110, 23);
        tb.TextAlign = HorizontalAlignment.Right;
        Controls.Add(tb);
        return tb;
    }

    private void LoadDefaults()
    {
        _txtClick.Text = "1000";
        _txtWalkW.Text = "600";
        _txtHoldF.Text = "2500";
        _txtMaxStamina.Text = "15";
        _txtStamina.Text = "15";
        _txtStaminaWait.Text = "2000";
    }

    // ================= 参数 =================

    private struct Settings
    {
        public int ClickInterval;
        public int WalkW;
        public int HoldFMs;
        public int MaxStamina;
        public int InitStamina;
        public int StaminaWait;
    }

    private Settings ReadSettings()
    {
        Settings s = new Settings();
        s.ClickInterval = ParseBox(_txtClick, 50, 60000, "点击间隔");
        s.WalkW         = ParseBox(_txtWalkW, 0, 60000, "W 前进时长");
        s.HoldFMs       = ParseBox(_txtHoldF, 0, 60000, "砍后长按 F");
        s.MaxStamina    = ParseBox(_txtMaxStamina, 1, 999, "体力上限");
        s.InitStamina   = ParseBox(_txtStamina, 1, 999, "实时体力");
        s.StaminaWait   = ParseBox(_txtStaminaWait, 0, 60000, "按 Z 后等待");

        return s;
    }

    private int ParseBox(TextBox tb, int min, int max, string name)
    {
        int v;
        if (!int.TryParse(tb.Text.Trim(), out v))
            throw new ArgumentException(string.Format("「{0}」必须填整数", name));
        if (v < min || v > max)
            throw new ArgumentException(string.Format("「{0}」超出范围（{1} ~ {2}）", name, min, max));
        return v;
    }

    // ================= 开关 =================

    private void Toggle()
    {
        if (_running)
        {
            StopWork();
            return;
        }

        Settings s;
        try
        {
            s = ReadSettings();
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.Message, "参数有误", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        StartWork(s);
    }

    private void StartWork(Settings s)
    {
        _running = true;
        _btnToggle.Text = "停止 (F10)";
        _f10Down = true;   // 若 F10 仍按着，不要立刻被判定为停止
        SetStatus("运行中 —— 请切换到游戏窗口");

        _worker = new Thread(delegate() { WorkLoop(s); });
        _worker.IsBackground = true;
        _worker.Start();
    }

    private void StopWork()
    {
        _running = false;
        Thread w = _worker;
        if (w != null && w.IsAlive) w.Join(2000);
        _worker = null;
        _btnToggle.Text = "开始 (F10)";
        SetStatus("已停止");
    }

    private void HotkeyTick(object sender, EventArgs e)
    {
        bool down = (GetAsyncKeyState(VkF10) & 0x8000) != 0;
        bool pressed = down && !_f10Down;
        _f10Down = down;
        if (pressed) Toggle();
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        _running = false;
        Thread w = _worker;
        if (w != null && w.IsAlive) w.Join(1000);
        base.OnFormClosing(e);
    }

    // ================= 主循环 =================

    private void WorkLoop(Settings s)
    {
        int staminaLeft = s.InitStamina;
        int clicks = 0;
        int trees = 0;

        try
        {
            if (!Wait(300)) return;   // 给切窗口留点时间

            while (_running)
            {
                for (int i = 0; i < 3; i++)
                {
                    if (!_running) return;

                    LeftClick();
                    clicks++;
                    staminaLeft--;
                    ShowProgress(trees, clicks, staminaLeft);

                    // 每一次点击之后都等一个点击间隔（含第 3 下）
                    if (!Wait(s.ClickInterval)) return;

                    if (staminaLeft <= 0)
                    {
                        SetStatus(string.Format("回体力中… | 已砍 {0} 棵 | 点击 {1} 次", trees, clicks));
                        PressKey(VkZ);
                        if (!Wait(s.StaminaWait)) return;
                        staminaLeft = s.MaxStamina;
                        ShowProgress(trees, clicks, staminaLeft);
                    }
                }

                // 要是没砍到这有个后摇
                Wait(1000);

                if (!_running) return;

                trees++;
                ShowProgress(trees, clicks, staminaLeft);

                // 砍完一棵后长按 F；设为 0 则整段跳过
                if (s.HoldFMs > 0)
                {
                    SetStatus(string.Format("长按 F 中… | 已砍 {0} 棵 | 点击 {1} 次", trees, clicks));
                    if (!HoldKey(VkF, s.HoldFMs)) return;
                }

                if (!HoldKey(VkW, s.WalkW)) return;
            }
        }
        finally
        {
            ReleaseEverything();
        }
    }

    private void ShowProgress(int trees, int clicks, int staminaLeft)
    {
        SetStaminaBox(staminaLeft);
        SetStatus(string.Format("已砍 {0} 棵 | 点击 {1} 次 | 剩余体力 {2} 次",
            trees, clicks, staminaLeft));
    }

    // 把当前体力写回界面，停止后下次开始直接沿用
    private void SetStaminaBox(int staminaLeft)
    {
        if (IsDisposed) return;
        try
        {
            BeginInvoke((Action)delegate { _txtStamina.Text = staminaLeft.ToString(); });
        }
        catch (ObjectDisposedException) { }
        catch (InvalidOperationException) { }
    }

    private void SetStatus(string text)
    {
        if (IsDisposed) return;
        try
        {
            BeginInvoke((Action)delegate { _lblStatus.Text = text; });
        }
        catch (ObjectDisposedException) { }
        catch (InvalidOperationException) { }
    }

    // ================= 计时 =================

    // 等待指定毫秒；期间一旦停止就返回 false
    private bool Wait(int ms)
    {
        Stopwatch sw = Stopwatch.StartNew();
        while (true)
        {
            if (!_running) return false;

            long remain = ms - sw.ElapsedMilliseconds;
            if (remain <= 0) return true;

            if (remain > 20) Thread.Sleep((int)Math.Min(remain - 8, 15L));
            else Thread.SpinWait(1500);
        }
    }

    // ================= 输入注入 =================

    private bool HoldKey(int vk, int ms)
    {
        KeyEvent(vk, false);
        bool ok = Wait(ms);
        KeyEvent(vk, true);
        return ok;
    }

    private void PressKey(int vk)
    {
        KeyEvent(vk, false);
        Thread.Sleep(40);
        KeyEvent(vk, true);
    }

    private void LeftClick()
    {
        SendMouse(MouseLeftDown);
        Thread.Sleep(20);
        SendMouse(MouseLeftUp);
    }

    private void ReleaseEverything()
    {
        KeyEvent(VkW, true);
        KeyEvent(VkF, true);
        KeyEvent(VkZ, true);
        SendMouse(MouseLeftUp);
    }

    private void KeyEvent(int vk, bool up)
    {
        INPUT[] arr = new INPUT[1];
        arr[0].type = InputKeyboard;
        arr[0].U.ki.wScan = (ushort)MapVirtualKey((uint)vk, 0);
        arr[0].U.ki.dwFlags = KeyEventFScanCode | (up ? KeyEventFKeyUp : 0u);
        Send(arr);
    }

    private void SendMouse(uint flags)
    {
        INPUT[] arr = new INPUT[1];
        arr[0].type = InputMouse;
        arr[0].U.mi.dwFlags = flags;
        Send(arr);
    }

    private void Send(INPUT[] arr)
    {
        uint sent = SendInput((uint)arr.Length, arr, Marshal.SizeOf(typeof(INPUT)));
        if (sent == 0 && !_warned)
        {
            _warned = true;
            SetStatus("SendInput 被拒绝：请确认以管理员身份运行");
        }
    }

    // ================= Win32 =================

    [StructLayout(LayoutKind.Sequential)]
    private struct INPUT
    {
        public uint type;
        public InputUnion U;
    }

    [StructLayout(LayoutKind.Explicit)]
    private struct InputUnion
    {
        [FieldOffset(0)] public MOUSEINPUT mi;
        [FieldOffset(0)] public KEYBDINPUT ki;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MOUSEINPUT
    {
        public int dx;
        public int dy;
        public uint mouseData;
        public uint dwFlags;
        public uint time;
        public IntPtr dwExtraInfo;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct KEYBDINPUT
    {
        public ushort wVk;
        public ushort wScan;
        public uint dwFlags;
        public uint time;
        public IntPtr dwExtraInfo;
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern uint SendInput(uint nInputs, INPUT[] pInputs, int cbSize);

    [DllImport("user32.dll")]
    private static extern short GetAsyncKeyState(int vKey);

    [DllImport("user32.dll")]
    private static extern uint MapVirtualKey(uint uCode, uint uMapType);
}
