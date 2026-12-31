using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Threading;
using System.Windows.Forms;

namespace ParrotVoice
{
    public class ParrotPanelForm : Form
    {
        private const int WM_NCHITTEST = 0x0084;
        private const int HTCLIENT = 1;
        private const int HTLEFT = 10;
        private const int HTRIGHT = 11;
        private const int HTTOP = 12;
        private const int HTTOPLEFT = 13;
        private const int HTTOPRIGHT = 14;
        private const int HTBOTTOM = 15;
        private const int HTBOTTOMLEFT = 16;
        private const int HTBOTTOMRIGHT = 17;
        private const int ResizeGripThickness = 7;

        private readonly CapturedContext _ctx;
        private readonly AppConfig _cfg;
        private float[] _rawSamples;
        private int _sampleRate;
        private float[] _processedSamples;
        private VoiceEffectParams _effectParams;

        private readonly bool _isDark;
        private readonly Color _bgColor;
        private readonly Color _cardColor;
        private readonly Color _borderColor;
        private readonly Color _textColor;
        private readonly Color _subTextColor;
        private readonly Color _accentColor;

        private Panel _header;
        private Label _lblTitle;
        private Label _lblDuration;
        private Button _btnClose;

        private Panel _waveCard;
        private Panel _wavePanel;
        private Button _btnPreview;
        private Button _btnRecapture;
        private Button _btnSave;

        private Panel _presetCard;
        private readonly Dictionary<VoicePreset, Button> _presetButtons = new Dictionary<VoicePreset, Button>();
        private readonly VoicePreset[] _presetOrder = new VoicePreset[]
        {
            VoicePreset.Original, VoicePreset.Parrot, VoicePreset.Loli, VoicePreset.Uncle,
            VoicePreset.Chipmunk, VoicePreset.Robot, VoicePreset.Ghost, VoicePreset.Custom
        };
        private Panel _customPanel;
        private TrackBar _trkPitch;
        private TrackBar _trkSpeed;
        private TrackBar _trkReverb;
        private Label _lblPitchVal;
        private Label _lblSpeedVal;
        private Label _lblReverbVal;
        private bool _updatingSliders;

        private Panel _modeCard;
        private RadioButton _rbVoiceBubble;
        private RadioButton _rbAudioFile;
        private Label _lblModeHint;
        private LinkLabel _lnkInstallVb;
        private LinkLabel _lnkSettings;

        private Panel _sendCard;
        private Button _btnSendBack;
        private TextBox _txtForward;
        private Button _btnForward;
        private FlowLayoutPanel _recentFlow;
        private Label _lblStatus;

        private bool _isPlaying;
        private bool _isBusy;
        private Point _dragStart;
        private bool _dragging;

        public event Action<CapturedContext> RecaptureRequested;
        public event Action OpenSettingsRequested;

        public ParrotPanelForm(CapturedContext ctx, AppConfig cfg, CaptureResult capture)
        {
            _ctx = ctx;
            _cfg = cfg;
            _rawSamples = capture.MonoSamples;
            _sampleRate = capture.SampleRate;

            _isDark = ctx.IsDarkTheme;
            _bgColor = _isDark ? Color.FromArgb(30, 33, 38) : Color.FromArgb(248, 250, 252);
            _cardColor = _isDark ? Color.FromArgb(40, 44, 52) : Color.White;
            _borderColor = _isDark ? Color.FromArgb(64, 69, 80) : Color.FromArgb(222, 228, 236);
            _textColor = _isDark ? Color.FromArgb(240, 243, 248) : Color.FromArgb(26, 30, 36);
            _subTextColor = _isDark ? Color.FromArgb(154, 162, 176) : Color.FromArgb(106, 116, 130);
            _accentColor = (ctx.Client == ClientKind.WeChat)
                ? Color.FromArgb(7, 193, 96)
                : Color.FromArgb(0, 153, 255);

            VoicePreset initPreset = ParsePreset(cfg.LastPreset);
            _effectParams = VoiceEffectParams.FromPreset(initPreset);

            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.Manual;
            TopMost = true;
            DoubleBuffered = true;
            SetStyle(ControlStyles.ResizeRedraw, true);
            MinimumSize = new Size(430, 560);
            Size = new Size(Math.Max(430, cfg.PanelWidth), Math.Max(560, cfg.PanelHeight));
            BackColor = _bgColor;
            ForeColor = _textColor;
            Font = new Font("Microsoft YaHei UI", 9f);
            KeyPreview = true;

            BuildUi();
            LayoutControls();
            PositionNearClick(ctx.ClickPoint);
            ApplyPresetSelection(initPreset, true);
            RefreshSendModeUi();
            SetStatus(capture.Message + " · 可拖拽窗口任意边框调节大小", false);

            Resize += delegate { LayoutControls(); };
            ResizeEnd += delegate
            {
                if (Width >= MinimumSize.Width && Height >= MinimumSize.Height)
                {
                    _cfg.PanelWidth = Width;
                    _cfg.PanelHeight = Height;
                    _cfg.Save();
                }
            };
        }

        protected override CreateParams CreateParams
        {
            get
            {
                CreateParams cp = base.CreateParams;
                cp.ClassStyle |= 0x00020000; // CS_DROPSHADOW
                return cp;
            }
        }

        // Enable native 8-direction mouse border/corner resizing on borderless window
        protected override void WndProc(ref Message m)
        {
            if (m.Msg == WM_NCHITTEST)
            {
                base.WndProc(ref m);
                if ((int)m.Result == HTCLIENT)
                {
                    Point pt = PointToClient(new Point(m.LParam.ToInt32()));
                    bool left = pt.X <= ResizeGripThickness;
                    bool right = pt.X >= ClientSize.Width - ResizeGripThickness;
                    bool top = pt.Y <= ResizeGripThickness;
                    bool bottom = pt.Y >= ClientSize.Height - ResizeGripThickness;

                    // Larger bottom-right corner hit zone for effortless diagonal drag
                    if (pt.X >= ClientSize.Width - 16 && pt.Y >= ClientSize.Height - 16)
                    {
                        m.Result = (IntPtr)HTBOTTOMRIGHT;
                        return;
                    }
                    if (top && left) { m.Result = (IntPtr)HTTOPLEFT; return; }
                    if (top && right) { m.Result = (IntPtr)HTTOPRIGHT; return; }
                    if (bottom && left) { m.Result = (IntPtr)HTBOTTOMLEFT; return; }
                    if (bottom && right) { m.Result = (IntPtr)HTBOTTOMRIGHT; return; }
                    if (left) { m.Result = (IntPtr)HTLEFT; return; }
                    if (right) { m.Result = (IntPtr)HTRIGHT; return; }
                    if (top) { m.Result = (IntPtr)HTTOP; return; }
                    if (bottom) { m.Result = (IntPtr)HTBOTTOM; return; }
                }
                return;
            }
            base.WndProc(ref m);
        }

        private void PositionNearClick(Point pt)
        {
            Screen scr = Screen.FromPoint(pt);
            Rectangle wa = scr.WorkingArea;
            int x = pt.X + 24;
            if (x + Width > wa.Right - 10) x = pt.X - Width - 24;
            if (x < wa.Left + 10) x = wa.Left + (wa.Width - Width) / 2;
            int y = pt.Y - 110;
            if (y + Height > wa.Bottom - 10) y = wa.Bottom - Height - 10;
            if (y < wa.Top + 10) y = wa.Top + 10;
            Location = new Point(x, y);
        }

        private void BuildUi()
        {
            // Header (draggable title bar)
            _header = new Panel { BackColor = _cardColor };
            _header.Paint += delegate(object s, PaintEventArgs e)
            {
                e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
                GluedMenuForm.DrawParrotIcon(e.Graphics, new Rectangle(14, 11, 26, 26), _accentColor);
                using (Pen p = new Pen(_borderColor))
                    e.Graphics.DrawLine(p, 0, _header.Height - 1, _header.Width, _header.Height - 1);
            };
            _header.MouseDown += delegate(object s, MouseEventArgs e)
            {
                if (e.Button == MouseButtons.Left && e.Y > ResizeGripThickness) { _dragging = true; _dragStart = e.Location; }
            };
            _header.MouseMove += delegate(object s, MouseEventArgs e)
            {
                if (_dragging) Location = new Point(Left + e.X - _dragStart.X, Top + e.Y - _dragStart.Y);
            };
            _header.MouseUp += delegate { _dragging = false; };

            _lblTitle = new Label
            {
                Text = "鹦鹉学舌 · " + _ctx.ClientDisplayName,
                Location = new Point(48, 12),
                AutoSize = true,
                Font = new Font("Microsoft YaHei UI", 10.5f, FontStyle.Bold),
                ForeColor = _textColor,
                BackColor = Color.Transparent
            };
            _lblTitle.MouseDown += delegate(object s, MouseEventArgs e)
            {
                if (e.Button == MouseButtons.Left) { _dragging = true; _dragStart = new Point(e.X + _lblTitle.Left, e.Y + _lblTitle.Top); }
            };
            _lblTitle.MouseMove += delegate(object s, MouseEventArgs e)
            {
                if (_dragging) Location = new Point(Left + e.X + _lblTitle.Left - _dragStart.X, Top + e.Y + _lblTitle.Top - _dragStart.Y);
            };
            _lblTitle.MouseUp += delegate { _dragging = false; };

            _lblDuration = new Label
            {
                Text = "0.0s",
                AutoSize = true,
                Font = new Font("Microsoft YaHei UI", 8.5f),
                ForeColor = _accentColor,
                BackColor = Color.Transparent
            };

            _btnClose = new Button
            {
                Text = "✕",
                Size = new Size(34, 34),
                FlatStyle = FlatStyle.Flat,
                BackColor = Color.Transparent,
                ForeColor = _subTextColor,
                Cursor = Cursors.Hand,
                Font = new Font("Microsoft YaHei UI", 9.5f)
            };
            _btnClose.FlatAppearance.BorderSize = 0;
            _btnClose.Click += delegate { Close(); };

            _header.Controls.Add(_lblTitle);
            _header.Controls.Add(_lblDuration);
            _header.Controls.Add(_btnClose);
            Controls.Add(_header);

            // 1. Waveform + Preview card
            _waveCard = CreateCard();
            _wavePanel = new Panel { BackColor = _isDark ? Color.FromArgb(26, 29, 34) : Color.FromArgb(242, 245, 249) };
            _wavePanel.Paint += WavePanel_Paint;

            _btnPreview = CreateActionButton("▶ 试听效果", _accentColor, Color.White);
            _btnPreview.Click += delegate { TogglePreview(); };

            _btnRecapture = CreateActionButton("重新采集",
                _isDark ? Color.FromArgb(56, 60, 70) : Color.FromArgb(236, 240, 246), _textColor);
            _btnRecapture.Click += delegate
            {
                AudioEngine.StopPreview();
                Close();
                Action<CapturedContext> ev = RecaptureRequested;
                if (ev != null) ev(_ctx);
            };

            _btnSave = CreateActionButton("另存音频",
                _isDark ? Color.FromArgb(56, 60, 70) : Color.FromArgb(236, 240, 246), _textColor);
            _btnSave.Click += delegate { SaveCurrentAudioAs(); };

            _waveCard.Controls.Add(_wavePanel);
            _waveCard.Controls.Add(_btnPreview);
            _waveCard.Controls.Add(_btnRecapture);
            _waveCard.Controls.Add(_btnSave);
            Controls.Add(_waveCard);

            // 2. Voice presets card
            _presetCard = CreateCard();
            Label lblPreset = new Label
            {
                Text = "1. 选择原声或变声效果",
                Location = new Point(12, 10),
                AutoSize = true,
                Font = new Font("Microsoft YaHei UI", 9f, FontStyle.Bold),
                ForeColor = _textColor
            };
            _presetCard.Controls.Add(lblPreset);

            foreach (VoicePreset vp in _presetOrder)
            {
                VoicePreset localVp = vp;
                Button b = new Button
                {
                    Text = VoiceEffectParams.GetPresetLabel(localVp),
                    FlatStyle = FlatStyle.Flat,
                    Cursor = Cursors.Hand,
                    Font = new Font("Microsoft YaHei UI", 8.5f)
                };
                b.FlatAppearance.BorderSize = 1;
                b.Click += delegate { ApplyPresetSelection(localVp, false); };
                _presetButtons[localVp] = b;
                _presetCard.Controls.Add(b);
            }

            _customPanel = new Panel { BackColor = Color.Transparent };
            BuildSliderRow(_customPanel, 0, "音调", -120, 120, 0, out _trkPitch, out _lblPitchVal);
            BuildSliderRow(_customPanel, 22, "语速", 60, 180, 100, out _trkSpeed, out _lblSpeedVal);
            BuildSliderRow(_customPanel, 44, "混响", 0, 80, 0, out _trkReverb, out _lblReverbVal);

            EventHandler onSliderChanged = delegate
            {
                if (_updatingSliders) return;
                _effectParams.Preset = VoicePreset.Custom;
                _effectParams.PitchSemitones = _trkPitch.Value / 10.0;
                _effectParams.SpeedRatio = _trkSpeed.Value / 100.0;
                _effectParams.ReverbMix = _trkReverb.Value / 100.0;
                _effectParams.EnableRobot = false;
                _effectParams.EnableParrotTone = false;
                UpdateSliderLabels();
                HighlightPresetButtons(VoicePreset.Custom);
                ReprocessAudioAsync();
            };
            _trkPitch.ValueChanged += onSliderChanged;
            _trkSpeed.ValueChanged += onSliderChanged;
            _trkReverb.ValueChanged += onSliderChanged;
            _presetCard.Controls.Add(_customPanel);
            Controls.Add(_presetCard);

            // 3. Send mode card
            _modeCard = CreateCard();
            Label lblMode = new Label
            {
                Text = "2. 发送形态（QQ / 微信双模式）",
                Location = new Point(12, 8),
                AutoSize = true,
                Font = new Font("Microsoft YaHei UI", 9f, FontStyle.Bold),
                ForeColor = _textColor
            };

            _rbVoiceBubble = new RadioButton
            {
                Text = "发真语音条 (配 VB-Cable)",
                Location = new Point(14, 30),
                AutoSize = true,
                ForeColor = _textColor,
                Cursor = Cursors.Hand
            };
            _rbAudioFile = new RadioButton
            {
                Text = "发音频文件 (免驱立即可用)",
                Location = new Point(196, 30),
                AutoSize = true,
                ForeColor = _textColor,
                Cursor = Cursors.Hand
            };

            string savedMode = (_ctx.Client == ClientKind.WeChat) ? _cfg.WeChatSendMode : _cfg.QQSendMode;
            if (string.Equals(savedMode, "voice", StringComparison.OrdinalIgnoreCase)) _rbVoiceBubble.Checked = true;
            else _rbAudioFile.Checked = true;

            _rbVoiceBubble.CheckedChanged += delegate { SaveModePreference(); RefreshSendModeUi(); };
            _rbAudioFile.CheckedChanged += delegate { SaveModePreference(); RefreshSendModeUi(); };

            _lnkInstallVb = new LinkLabel
            {
                Text = "一键安装 VB-Cable",
                AutoSize = true,
                LinkColor = Color.FromArgb(230, 126, 34),
                ActiveLinkColor = Color.FromArgb(230, 126, 34),
                Font = new Font("Microsoft YaHei UI", 8.2f, FontStyle.Bold),
                Visible = false
            };
            _lnkInstallVb.LinkClicked += delegate { TriggerInstallVbCable(); };

            _lnkSettings = new LinkLabel
            {
                Text = "声卡 / 设置",
                AutoSize = true,
                LinkColor = _accentColor,
                ActiveLinkColor = _accentColor,
                Font = new Font("Microsoft YaHei UI", 8.2f)
            };
            _lnkSettings.LinkClicked += delegate
            {
                Action ev = OpenSettingsRequested;
                if (ev != null) ev();
                RefreshSendModeUi();
            };

            _lblModeHint = new Label
            {
                ForeColor = _subTextColor,
                Font = new Font("Microsoft YaHei UI", 7.9f)
            };

            _modeCard.Controls.Add(lblMode);
            _modeCard.Controls.Add(_rbVoiceBubble);
            _modeCard.Controls.Add(_rbAudioFile);
            _modeCard.Controls.Add(_lnkInstallVb);
            _modeCard.Controls.Add(_lnkSettings);
            _modeCard.Controls.Add(_lblModeHint);
            Controls.Add(_modeCard);

            // 4. Target & Action card
            _sendCard = CreateCard();
            Label lblSend = new Label
            {
                Text = "3. 发回此人/群 或 转发给其他好友/群",
                Location = new Point(12, 8),
                AutoSize = true,
                Font = new Font("Microsoft YaHei UI", 9f, FontStyle.Bold),
                ForeColor = _textColor
            };

            _btnSendBack = CreateActionButton("↩ 直接发回当前聊天 / 群", _accentColor, Color.White);
            _btnSendBack.Font = new Font("Microsoft YaHei UI", 9.5f, FontStyle.Bold);
            _btnSendBack.Click += delegate { ExecuteSend(""); };

            _txtForward = new TextBox
            {
                BackColor = _isDark ? Color.FromArgb(26, 29, 34) : Color.FromArgb(245, 247, 250),
                ForeColor = _textColor,
                BorderStyle = BorderStyle.FixedSingle,
                Font = new Font("Microsoft YaHei UI", 9f)
            };
            _txtForward.KeyDown += delegate(object s, KeyEventArgs e)
            {
                if (e.KeyCode == Keys.Enter)
                {
                    e.SuppressKeyPress = true;
                    ExecuteSend(_txtForward.Text);
                }
            };

            _btnForward = CreateActionButton("↪ 搜索转发",
                _isDark ? Color.FromArgb(62, 68, 80) : Color.FromArgb(38, 44, 54), Color.White);
            _btnForward.Click += delegate
            {
                if (string.IsNullOrWhiteSpace(_txtForward.Text))
                {
                    SetStatus("请先输入要转发的好友备注或群名称", true);
                    _txtForward.Focus();
                    return;
                }
                ExecuteSend(_txtForward.Text);
            };

            _recentFlow = new FlowLayoutPanel
            {
                WrapContents = true,
                AutoScroll = true,
                BackColor = Color.Transparent
            };
            PopulateRecentChips();

            _sendCard.Controls.Add(lblSend);
            _sendCard.Controls.Add(_btnSendBack);
            _sendCard.Controls.Add(_txtForward);
            _sendCard.Controls.Add(_btnForward);
            _sendCard.Controls.Add(_recentFlow);
            Controls.Add(_sendCard);

            _lblStatus = new Label
            {
                ForeColor = _subTextColor,
                Font = new Font("Microsoft YaHei UI", 8.2f)
            };
            Controls.Add(_lblStatus);

            KeyDown += delegate(object s, KeyEventArgs e)
            {
                if (e.KeyCode == Keys.Escape) Close();
            };

            FormClosed += delegate { AudioEngine.StopPreview(); };
        }

        private void LayoutControls()
        {
            if (_header == null) return;
            SuspendLayout();
            try
            {
                int W = ClientSize.Width;
                int H = ClientSize.Height;
                int pad = 14;
                int cardW = Math.Max(360, W - pad * 2);

                // Header
                _header.SetBounds(1, 1, W - 2, 48);
                _btnClose.Location = new Point(_header.Width - 42, 7);
                _lblDuration.Location = new Point(Math.Max(185, _lblTitle.Right + 14), 16);

                int extraH = Math.Max(0, H - 600);
                int waveExtraH = Math.Min(70, extraH / 2);
                int recentExtraH = Math.Max(0, extraH - waveExtraH);

                int y = 58;

                // Wave card
                int waveCardH = 82 + waveExtraH;
                _waveCard.SetBounds(pad, y, cardW, waveCardH);
                _wavePanel.SetBounds(12, 10, cardW - 24, 34 + waveExtraH);
                int btnY = _wavePanel.Bottom + 8;
                _btnPreview.SetBounds(12, btnY, 118, 26);
                _btnRecapture.SetBounds(140, btnY, 88, 26);
                _btnSave.SetBounds(236, btnY, 88, 26);
                _wavePanel.Invalidate();
                y += waveCardH + 10;

                // Presets card
                int presetCardH = 184;
                _presetCard.SetBounds(pad, y, cardW, presetCardH);
                int gapX = 8;
                int bw = Math.Max(72, (cardW - 24 - gapX * 3) / 4);
                int bh = 30;
                for (int i = 0; i < _presetOrder.Length; i++)
                {
                    int col = i % 4;
                    int row = i / 4;
                    _presetButtons[_presetOrder[i]].SetBounds(12 + col * (bw + gapX), 36 + row * (bh + 8), bw, bh);
                }
                _customPanel.SetBounds(10, 114, cardW - 20, 66);
                LayoutSliderRow(_customPanel, 0, _trkPitch, _lblPitchVal);
                LayoutSliderRow(_customPanel, 22, _trkSpeed, _lblSpeedVal);
                LayoutSliderRow(_customPanel, 44, _trkReverb, _lblReverbVal);
                y += presetCardH + 10;

                // Send mode card
                int modeCardH = 88;
                _modeCard.SetBounds(pad, y, cardW, modeCardH);
                _lnkSettings.Location = new Point(cardW - _lnkSettings.Width - 12, 9);
                _lnkInstallVb.Location = new Point(_lnkSettings.Left - _lnkInstallVb.Width - 12, 9);
                _lblModeHint.SetBounds(14, 54, cardW - 28, 30);
                y += modeCardH + 10;

                // Send card (takes remaining height nicely)
                int statusH = 26;
                int sendCardH = Math.Max(136, H - y - statusH - 6);
                _sendCard.SetBounds(pad, y, cardW, sendCardH);
                _btnSendBack.SetBounds(12, 32, cardW - 24, 34);
                _btnForward.SetBounds(cardW - 98, 73, 86, 27);
                _txtForward.SetBounds(12, 74, Math.Max(120, _btnForward.Left - 20), 26);
                _recentFlow.SetBounds(10, 106, cardW - 20, Math.Max(26, sendCardH - 112));

                _lblStatus.SetBounds(16, H - statusH + 2, W - 40, 20);
            }
            finally
            {
                ResumeLayout(true);
            }
        }

        private void LayoutSliderRow(Panel parent, int top, TrackBar trk, Label valLbl)
        {
            int w = parent.Width;
            trk.SetBounds(38, top - 2, Math.Max(80, w - 112), 22);
            valLbl.SetBounds(w - 70, top + 2, 68, 18);
        }

        private void BuildSliderRow(Panel parent, int top, string label, int min, int max, int val, out TrackBar trk, out Label valLbl)
        {
            Label l = new Label { Text = label, Location = new Point(2, top + 2), Size = new Size(34, 18), ForeColor = _subTextColor, Font = new Font("Microsoft YaHei UI", 8f) };
            trk = new TrackBar { Minimum = min, Maximum = max, Value = val, TickStyle = TickStyle.None, AutoSize = false };
            valLbl = new Label { TextAlign = ContentAlignment.MiddleRight, ForeColor = _textColor, Font = new Font("Microsoft YaHei UI", 8f) };
            parent.Controls.Add(l);
            parent.Controls.Add(trk);
            parent.Controls.Add(valLbl);
        }

        private Panel CreateCard()
        {
            Panel p = new Panel { BackColor = _cardColor };
            p.Paint += delegate(object s, PaintEventArgs e)
            {
                using (Pen pen = new Pen(_borderColor)) e.Graphics.DrawRectangle(pen, 0, 0, p.Width - 1, p.Height - 1);
            };
            return p;
        }

        private Button CreateActionButton(string text, Color bg, Color fg)
        {
            Button b = new Button { Text = text, FlatStyle = FlatStyle.Flat, BackColor = bg, ForeColor = fg, Cursor = Cursors.Hand, Font = new Font("Microsoft YaHei UI", 8.5f) };
            b.FlatAppearance.BorderSize = 0;
            return b;
        }

        private void PopulateRecentChips()
        {
            _recentFlow.Controls.Clear();
            _recentFlow.Controls.Add(new Label { Text = "最近:", AutoSize = true, ForeColor = _subTextColor, Margin = new Padding(0, 4, 4, 0), Font = new Font("Microsoft YaHei UI", 7.8f) });
            if (_cfg.RecentTargets == null || _cfg.RecentTargets.Count == 0)
            {
                _recentFlow.Controls.Add(new Label { Text = "输入备注/群名后点「搜索转发」即可自动记住", AutoSize = true, ForeColor = _subTextColor, Margin = new Padding(0, 4, 0, 0), Font = new Font("Microsoft YaHei UI", 7.8f) });
                return;
            }
            int shown = 0;
            foreach (string t in _cfg.RecentTargets)
            {
                if (shown++ >= 10) break;
                string targetCopy = t;
                Button chip = new Button
                {
                    Text = targetCopy.Length > 12 ? targetCopy.Substring(0, 11) + "…" : targetCopy,
                    AutoSize = true, Height = 22, FlatStyle = FlatStyle.Flat,
                    BackColor = _isDark ? Color.FromArgb(52, 56, 66) : Color.FromArgb(236, 240, 246),
                    ForeColor = _textColor, Margin = new Padding(0, 1, 5, 3), Padding = new Padding(4, 0, 4, 0),
                    Cursor = Cursors.Hand, Font = new Font("Microsoft YaHei UI", 7.8f)
                };
                chip.FlatAppearance.BorderSize = 0;
                chip.Click += delegate { _txtForward.Text = targetCopy; _txtForward.Focus(); };
                _recentFlow.Controls.Add(chip);
            }
        }

        private void ApplyPresetSelection(VoicePreset preset, bool silent)
        {
            AudioEngine.StopPreview();
            _isPlaying = false;
            _btnPreview.Text = "▶ 试听效果";

            if (preset != VoicePreset.Custom) _effectParams = VoiceEffectParams.FromPreset(preset);
            else _effectParams.Preset = VoicePreset.Custom;

            _cfg.LastPreset = preset.ToString();
            _cfg.Save();

            _updatingSliders = true;
            _trkPitch.Value = Math.Max(_trkPitch.Minimum, Math.Min(_trkPitch.Maximum, (int)Math.Round(_effectParams.PitchSemitones * 10.0)));
            _trkSpeed.Value = Math.Max(_trkSpeed.Minimum, Math.Min(_trkSpeed.Maximum, (int)Math.Round(_effectParams.SpeedRatio * 100.0)));
            _trkReverb.Value = Math.Max(_trkReverb.Minimum, Math.Min(_trkReverb.Maximum, (int)Math.Round(_effectParams.ReverbMix * 100.0)));
            _updatingSliders = false;
            UpdateSliderLabels();
            HighlightPresetButtons(preset);
            ReprocessAudioAsync();
            if (!silent) SetStatus("已切换效果：" + VoiceEffectParams.GetPresetLabel(preset), false);
        }

        private void UpdateSliderLabels()
        {
            double semi = _trkPitch.Value / 10.0;
            _lblPitchVal.Text = (semi >= 0 ? "+" : "") + string.Format("{0:F1} 半音", semi);
            _lblSpeedVal.Text = string.Format("{0:F2}x", _trkSpeed.Value / 100.0);
            _lblReverbVal.Text = string.Format("{0}%", _trkReverb.Value);
        }

        private void HighlightPresetButtons(VoicePreset active)
        {
            foreach (KeyValuePair<VoicePreset, Button> kv in _presetButtons)
            {
                bool sel = (kv.Key == active);
                kv.Value.BackColor = sel ? _accentColor : (_isDark ? Color.FromArgb(48, 52, 62) : Color.FromArgb(244, 246, 250));
                kv.Value.ForeColor = sel ? Color.White : _textColor;
                kv.Value.FlatAppearance.BorderColor = sel ? _accentColor : _borderColor;
            }
        }

        private void ReprocessAudioAsync()
        {
            VoiceEffectParams snap = new VoiceEffectParams
            {
                Preset = _effectParams.Preset,
                PitchSemitones = _effectParams.PitchSemitones,
                SpeedRatio = _effectParams.SpeedRatio,
                ReverbMix = _effectParams.ReverbMix,
                EnableRobot = _effectParams.EnableRobot,
                EnableParrotTone = _effectParams.EnableParrotTone,
                WarmthDb = _effectParams.WarmthDb,
                BrightnessDb = _effectParams.BrightnessDb
            };
            float[] src = _rawSamples;
            int sr = _sampleRate;

            ThreadPool.QueueUserWorkItem(delegate
            {
                float[] outBuf = VoiceDsp.Process(src, sr, snap);
                if (IsDisposed || !IsHandleCreated) return;
                try
                {
                    BeginInvoke((MethodInvoker)delegate
                    {
                        if (IsDisposed) return;
                        _processedSamples = outBuf;
                        _lblDuration.Text = string.Format("时长 {0:F1}s", (double)outBuf.Length / Math.Max(1, sr));
                        _wavePanel.Invalidate();
                    });
                }
                catch { }
            });
        }

        private void WavePanel_Paint(object sender, PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            float[] buf = _processedSamples ?? _rawSamples;
            if (buf == null || buf.Length == 0) return;

            int w = _wavePanel.Width, h = _wavePanel.Height, mid = h / 2;
            int bars = Math.Max(16, w / 4);
            int step = Math.Max(1, buf.Length / bars);
            using (SolidBrush br = new SolidBrush(_accentColor))
            {
                for (int i = 0; i < bars; i++)
                {
                    int s = i * step;
                    int end = Math.Min(buf.Length, s + step);
                    float peak = 0f;
                    for (int j = s; j < end; j += Math.Max(1, step / 24))
                    {
                        float a = Math.Abs(buf[j]);
                        if (a > peak) peak = a;
                    }
                    int bh = Math.Max(2, (int)(peak * (h - 6)));
                    g.FillRectangle(br, i * 4 + 1, mid - bh / 2, 2, bh);
                }
            }
        }

        private void TogglePreview()
        {
            if (_isPlaying)
            {
                AudioEngine.StopPreview();
                _isPlaying = false;
                _btnPreview.Text = "▶ 试听效果";
                return;
            }
            float[] buf = _processedSamples ?? _rawSamples;
            if (buf == null || buf.Length == 0) return;

            _isPlaying = true;
            _btnPreview.Text = "⏹ 停止试听";
            AudioEngine.PlayPreviewAsync(buf, _sampleRate, delegate
            {
                if (IsDisposed || !IsHandleCreated) return;
                try
                {
                    BeginInvoke((MethodInvoker)delegate
                    {
                        if (IsDisposed) return;
                        _isPlaying = false;
                        _btnPreview.Text = "▶ 试听效果";
                    });
                }
                catch { }
            });
        }

        private void SaveModePreference()
        {
            string val = _rbVoiceBubble.Checked ? "voice" : "file";
            if (_ctx.Client == ClientKind.WeChat) _cfg.WeChatSendMode = val;
            else _cfg.QQSendMode = val;
            _cfg.Save();
        }

        private void RefreshSendModeUi()
        {
            _lnkInstallVb.Visible = false;
            if (!_rbVoiceBubble.Checked)
            {
                _lblModeHint.Text = "免驱即用：将处理后的 MP3/WAV 直接粘贴到" + _ctx.ClientDisplayName + "发送，100% 有声不依赖虚拟声卡。";
                _lblModeHint.ForeColor = _subTextColor;
                LayoutControls();
                return;
            }

            if (_ctx.Client == ClientKind.QQ && string.Equals(_cfg.QQVoiceEngine, "onebot", StringComparison.OrdinalIgnoreCase))
            {
                _lblModeHint.Text = string.IsNullOrWhiteSpace(_cfg.OneBotBaseUrl)
                    ? "已选 OneBot 模式但未填地址：请在「声卡/设置」填写 OneBot URL，或改回 QQ 原生真语音条。"
                    : "已就绪：将通过本机 OneBot v11 发送 QQ 真语音条（转发框可填群名/好友名/群号）。";
                _lblModeHint.ForeColor = string.IsNullOrWhiteSpace(_cfg.OneBotBaseUrl) ? Color.FromArgb(224, 148, 34) : _accentColor;
                LayoutControls();
                return;
            }

            AudioDeviceInfo r, c;
            if (AudioEngine.FindVirtualCablePair(_cfg, out r, out c))
            {
                string trigger = (_ctx.Client == ClientKind.WeChat) ? "按住右 Alt" : "点 [🎤] + 按住蓝色录音圆钮";
                _lblModeHint.Text = "✓ 已就绪：将自动" + trigger + "并经虚拟声卡（" + c.Name + "）无损注入真语音条！";
                _lblModeHint.ForeColor = _accentColor;
            }
            else
            {
                _lnkInstallVb.Visible = true;
                _lblModeHint.Text = "⚠ 未装虚拟声卡 VB-Cable（戴耳机直录会发空语音）。请点上方橙色「一键安装 VB-Cable」，或先切「发音频文件」。";
                _lblModeHint.ForeColor = Color.FromArgb(224, 128, 30);
            }
            LayoutControls();
        }

        private void TriggerInstallVbCable()
        {
            if (_isBusy) return;
            _isBusy = true;
            SetStatus("正在下载免费虚拟声卡 VB-Cable 安装包...", false);
            Thread t = new Thread(delegate()
            {
                SendOutcome res = ClientSender.DownloadAndLaunchVbCableInstaller(delegate(string m) { SetStatus(m, false); });
                if (IsDisposed || !IsHandleCreated) return;
                BeginInvoke((MethodInvoker)delegate
                {
                    _isBusy = false;
                    SetStatus(res.Message, !res.Ok);
                    RefreshSendModeUi();
                });
            });
            t.IsBackground = true;
            t.Start();
        }

        private void ExecuteSend(string forwardTarget)
        {
            if (_isBusy) return;
            float[] buf = _processedSamples ?? _rawSamples;
            if (buf == null || buf.Length == 0)
            {
                SetStatus("当前没有可发送的音频。", true);
                return;
            }

            AudioEngine.StopPreview();
            _isPlaying = false;
            _btnPreview.Text = "▶ 试听效果";

            bool useVoiceBubble = _rbVoiceBubble.Checked;
            string targetClean = (forwardTarget ?? "").Trim();

            _isBusy = true;
            SetButtonsEnabled(false);
            Hide();

            Thread t = new Thread(delegate()
            {
                SendOutcome outcome;
                try
                {
                    Action<string> statusCb = delegate(string msg) { SetStatus(msg, false); };

                    if (_ctx.Client == ClientKind.WeChat && useVoiceBubble)
                    {
                        outcome = ClientSender.SendWeChatVoiceBubble(_ctx, buf, _sampleRate, _cfg, targetClean, statusCb);
                    }
                    else if (_ctx.Client == ClientKind.QQ && useVoiceBubble)
                    {
                        if (string.Equals(_cfg.QQVoiceEngine, "onebot", StringComparison.OrdinalIgnoreCase))
                        {
                            string basePath = Path.Combine(AppConfig.CacheDir, "parrot_" + DateTime.Now.ToString("yyyyMMdd_HHmmss"));
                            string savedPath = AudioEngine.SaveAudioFile(buf, _sampleRate, basePath, _cfg.PreferMp3ForFileSend);
                            string oneBotTarget = !string.IsNullOrEmpty(targetClean) ? targetClean : _ctx.WindowTitle;
                            outcome = ClientSender.SendQQOneBotVoiceBubble(_cfg, oneBotTarget, savedPath, statusCb);
                        }
                        else
                        {
                            outcome = ClientSender.SendQQNativeVoiceBubble(_ctx, buf, _sampleRate, _cfg, targetClean, statusCb);
                        }
                    }
                    else
                    {
                        string basePath = Path.Combine(AppConfig.CacheDir, "parrot_" + DateTime.Now.ToString("yyyyMMdd_HHmmss"));
                        string savedPath = AudioEngine.SaveAudioFile(buf, _sampleRate, basePath, _cfg.PreferMp3ForFileSend);
                        outcome = ClientSender.SendAsAudioFile(_ctx, savedPath, targetClean, statusCb);
                    }
                }
                catch (Exception ex)
                {
                    outcome = new SendOutcome { Ok = false, Message = "发送异常：" + ex.Message };
                }

                if (IsDisposed || !IsHandleCreated) return;
                BeginInvoke((MethodInvoker)delegate
                {
                    if (IsDisposed) return;
                    _isBusy = false;
                    SetButtonsEnabled(true);
                    RefreshSendModeUi();

                    if (outcome.Ok)
                    {
                        if (!string.IsNullOrEmpty(targetClean))
                        {
                            _cfg.AddRecentTarget(targetClean);
                            PopulateRecentChips();
                        }
                        Close();
                    }
                    else
                    {
                        Show();
                        Activate();
                        SetStatus("✕ " + outcome.Message, true);
                    }
                });
            });
            t.IsBackground = true;
            t.SetApartmentState(ApartmentState.STA);
            t.Start();
        }

        private void SaveCurrentAudioAs()
        {
            float[] buf = _processedSamples ?? _rawSamples;
            if (buf == null || buf.Length == 0) return;
            using (SaveFileDialog sfd = new SaveFileDialog())
            {
                sfd.Title = "另存鹦鹉语音";
                sfd.Filter = "WAV 无损音频 (*.wav)|*.wav";
                sfd.FileName = "parrot_" + DateTime.Now.ToString("yyyyMMdd_HHmmss") + ".wav";
                if (sfd.ShowDialog(this) == DialogResult.OK)
                {
                    AudioEngine.SaveWavFile(buf, _sampleRate, sfd.FileName);
                    SetStatus("已保存到：" + sfd.FileName, false);
                }
            }
        }

        private void SetButtonsEnabled(bool enabled)
        {
            _btnSendBack.Enabled = enabled;
            _btnForward.Enabled = enabled;
            _btnPreview.Enabled = enabled;
            _btnRecapture.Enabled = enabled;
        }

        private void SetStatus(string text, bool isError)
        {
            if (IsDisposed || !IsHandleCreated) return;
            if (InvokeRequired)
            {
                try { BeginInvoke((MethodInvoker)delegate { SetStatus(text, isError); }); } catch { }
                return;
            }
            _lblStatus.Text = text;
            _lblStatus.ForeColor = isError ? Color.FromArgb(228, 86, 86) : _subTextColor;
        }

        private static VoicePreset ParsePreset(string name)
        {
            try
            {
                if (!string.IsNullOrEmpty(name))
                    return (VoicePreset)Enum.Parse(typeof(VoicePreset), name, true);
            }
            catch { }
            return VoicePreset.Parrot;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            using (Pen pen = new Pen(_borderColor, 1f))
                e.Graphics.DrawRectangle(pen, 0, 0, Width - 1, Height - 1);

            // Subtle native-style bottom-right resize grip indicator
            Color gripCol = _isDark ? Color.FromArgb(100, 108, 120) : Color.FromArgb(172, 180, 192);
            using (Pen gp = new Pen(gripCol, 1.3f))
            {
                int w = ClientSize.Width, h = ClientSize.Height;
                e.Graphics.DrawLine(gp, w - 13, h - 3, w - 3, h - 13);
                e.Graphics.DrawLine(gp, w - 9, h - 3, w - 3, h - 9);
                e.Graphics.DrawLine(gp, w - 5, h - 3, w - 3, h - 5);
            }
        }
    }
}
