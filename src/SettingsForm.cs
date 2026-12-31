using System;
using System.Collections.Generic;
using System.Drawing;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

namespace ParrotVoice
{
    public class SettingsForm : Form
    {
        private readonly AppConfig _cfg;

        private CheckBox _chkWeChatStrict;
        private CheckBox _chkQQSmart;
        private CheckBox _chkProcLoopback;
        private CheckBox _chkPreferMp3;
        private CheckBox _chkAcousticFallback;
        private CheckBox _chkAutoStart;
        private NumericUpDown _numSilence;

        private ComboBox _cboVirtRender;
        private ComboBox _cboVirtCapture;
        private Label _lblVirtStatus;
        private Button _btnInstallVb;
        private Button _btnTestLoop;
        private Button _btnRestoreMic;

        private RadioButton _rbQQNative;
        private RadioButton _rbQQOneBot;
        private NumericUpDown _numQQMicX;
        private NumericUpDown _numQQMicY;
        private Button _btnCalibrateQQ;
        private TextBox _txtOneBotUrl;
        private TextBox _txtOneBotToken;
        private Label _lblOneBotStatus;

        private const string RunRegKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
        private const string RunAppName = "ParrotVoiceHelper";

        public SettingsForm(AppConfig cfg)
        {
            _cfg = cfg;
            Text = "鹦鹉语音助手 · 设置与真语音条向导";
            FormBorderStyle = FormBorderStyle.Sizable;
            MaximizeBox = true;
            MinimizeBox = false;
            StartPosition = FormStartPosition.CenterScreen;
            MinimumSize = new Size(560, 620);
            Size = new Size(600, 720);
            BackColor = Color.FromArgb(248, 250, 252);
            Font = new Font("Microsoft YaHei UI", 9f);

            BuildUi();
            LoadValues();
        }

        private void BuildUi()
        {
            Panel scrollHost = new Panel
            {
                Dock = DockStyle.Fill,
                AutoScroll = true,
                Padding = new Padding(12)
            };

            Panel footer = new Panel
            {
                Dock = DockStyle.Bottom,
                Height = 52,
                BackColor = Color.White
            };
            footer.Paint += delegate(object s, PaintEventArgs e)
            {
                using (Pen p = new Pen(Color.FromArgb(222, 228, 236)))
                    e.Graphics.DrawLine(p, 0, 0, footer.Width, 0);
            };

            _chkAutoStart = new CheckBox
            {
                Text = "开机自动启动（静默常驻托盘）",
                Location = new Point(16, 15),
                AutoSize = true
            };

            Button btnCancel = new Button
            {
                Text = "取消",
                Size = new Size(88, 32),
                Anchor = AnchorStyles.Top | AnchorStyles.Right,
                Location = new Point(footer.Width - 104, 10)
            };
            btnCancel.Click += delegate { DialogResult = DialogResult.Cancel; Close(); };

            Button btnSave = new Button
            {
                Text = "保存设置",
                Size = new Size(96, 32),
                Anchor = AnchorStyles.Top | AnchorStyles.Right,
                Location = new Point(footer.Width - 208, 10),
                BackColor = Color.FromArgb(7, 193, 96),
                ForeColor = Color.White,
                FlatStyle = FlatStyle.Flat
            };
            btnSave.FlatAppearance.BorderSize = 0;
            btnSave.Click += delegate { SaveAndClose(); };

            footer.Controls.AddRange(new Control[] { _chkAutoStart, btnSave, btnCancel });

            int y = 12;
            int gw = 540;

            // Group 1: Detection & Capture
            GroupBox grpDetect = new GroupBox
            {
                Text = "右键吸附与音频采集",
                Location = new Point(12, y),
                Size = new Size(gw, 148),
                Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right
            };

            _chkWeChatStrict = new CheckBox
            {
                Text = "微信精准语音条识别（仅识别语音气泡及「语音转文字」右键菜单）",
                Location = new Point(14, 24),
                AutoSize = true
            };
            _chkQQSmart = new CheckBox
            {
                Text = "QQ 语音条精准识别（优先本地 OCR 校验「转文字/倍速」，无 OCR 时才兜底）",
                Location = new Point(14, 48),
                AutoSize = true
            };
            _chkProcLoopback = new CheckBox
            {
                Text = "优先 Windows 11 进程级内录（只抓 QQ/微信，Win10 自动降级系统环回）",
                Location = new Point(14, 72),
                AutoSize = true
            };

            Label lblSil = new Label { Text = "静音自动停止(秒)：", Location = new Point(14, 104), AutoSize = true };
            _numSilence = new NumericUpDown
            {
                Location = new Point(136, 101),
                Size = new Size(64, 24),
                DecimalPlaces = 2,
                Increment = 0.1m,
                Minimum = 0.6m,
                Maximum = 4.0m
            };

            _chkPreferMp3 = new CheckBox
            {
                Text = "文件模式优先转 MP3（" + (string.IsNullOrEmpty(AudioEngine.FindFfmpegExe()) ? "未检出 ffmpeg，自动用 WAV" : "ffmpeg 已就绪") + "）",
                Location = new Point(214, 103),
                AutoSize = true
            };

            grpDetect.Controls.AddRange(new Control[] { _chkWeChatStrict, _chkQQSmart, _chkProcLoopback, lblSil, _numSilence, _chkPreferMp3 });
            scrollHost.Controls.Add(grpDetect);
            y += 158;

            // Group 2: Virtual Audio Cable (Universal for BOTH WeChat & QQ!)
            GroupBox grpVirt = new GroupBox
            {
                Text = "微信 & QQ 真语音条虚拟声卡通道（推荐免费 VB-Cable）",
                Location = new Point(12, y),
                Size = new Size(gw, 198),
                Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right
            };

            _lblVirtStatus = new Label
            {
                Location = new Point(14, 24),
                Size = new Size(gw - 28, 34),
                Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right,
                Font = new Font("Microsoft YaHei UI", 8.5f, FontStyle.Bold)
            };

            Label lblR = new Label { Text = "虚拟声卡输出端（如 CABLE Input）：", Location = new Point(14, 64), AutoSize = true };
            _cboVirtRender = new ComboBox
            {
                Location = new Point(232, 61),
                Size = new Size(gw - 248, 24),
                Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right,
                DropDownStyle = ComboBoxStyle.DropDownList
            };

            Label lblC = new Label { Text = "虚拟麦克风端（如 CABLE Output）：", Location = new Point(14, 94), AutoSize = true };
            _cboVirtCapture = new ComboBox
            {
                Location = new Point(232, 91),
                Size = new Size(gw - 248, 24),
                Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right,
                DropDownStyle = ComboBoxStyle.DropDownList
            };

            _chkAcousticFallback = new CheckBox
            {
                Text = "未装虚拟声卡时允许外放直录（仅适合用音箱外放且不戴耳机，戴耳机请勿勾选）",
                Location = new Point(14, 124),
                AutoSize = true,
                Font = new Font("Microsoft YaHei UI", 8.2f)
            };

            _btnInstallVb = new Button
            {
                Text = "一键安装 VB-Cable",
                Location = new Point(14, 154),
                Size = new Size(146, 28),
                BackColor = Color.FromArgb(7, 193, 96),
                ForeColor = Color.White,
                FlatStyle = FlatStyle.Flat
            };
            _btnInstallVb.FlatAppearance.BorderSize = 0;
            _btnInstallVb.Click += delegate { RunInstallVbCable(); };

            _btnTestLoop = new Button { Text = "实测回路音量", Location = new Point(168, 154), Size = new Size(100, 28) };
            _btnTestLoop.Click += delegate { RunLoopbackTest(); };

            _btnRestoreMic = new Button { Text = "恢复真实耳机/麦", Location = new Point(276, 154), Size = new Size(124, 28) };
            _btnRestoreMic.Click += delegate { RunRestoreRealAudio(); };

            Button btnRefreshAudio = new Button { Text = "刷新设备", Location = new Point(408, 154), Size = new Size(80, 28) };
            btnRefreshAudio.Click += delegate { PopulateAudioDevices(); };

            grpVirt.Controls.AddRange(new Control[]
            {
                _lblVirtStatus, lblR, _cboVirtRender, lblC, _cboVirtCapture,
                _chkAcousticFallback, _btnInstallVb, _btnTestLoop, _btnRestoreMic, btnRefreshAudio
            });
            scrollHost.Controls.Add(grpVirt);
            y += 208;

            // Group 3: QQ Voice Bubble Engine + Universal Calibration
            GroupBox grpQQ = new GroupBox
            {
                Text = "QQ PC 版（9.9+）真语音条发送与通用校准",
                Location = new Point(12, y),
                Size = new Size(gw, 212),
                Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right
            };

            _rbQQNative = new RadioButton
            {
                Text = "QQ 原生 [🎤] + 按住蓝色录音圆钮（推荐，配合 VB-Cable，免插件零封号）",
                Location = new Point(14, 24),
                AutoSize = true
            };

            Label lblOff = new Label
            {
                Text = "QQ 工具栏 [🎤] 逻辑偏移 X/Y：",
                Location = new Point(32, 52),
                AutoSize = true,
                ForeColor = Color.FromArgb(80, 90, 102),
                Font = new Font("Microsoft YaHei UI", 8.2f)
            };
            _numQQMicX = new NumericUpDown { Location = new Point(214, 49), Size = new Size(64, 22), Minimum = 40, Maximum = 700 };
            _numQQMicY = new NumericUpDown { Location = new Point(284, 49), Size = new Size(56, 22), Minimum = 4, Maximum = 100 };

            _btnCalibrateQQ = new Button
            {
                Text = "校准 QQ 麦克风位置 (3秒)",
                Location = new Point(348, 47),
                Size = new Size(168, 26)
            };
            _btnCalibrateQQ.Click += delegate { RunCalibrateQQMic(); };

            _rbQQOneBot = new RadioButton
            {
                Text = "OneBot v11 HTTP 接口发真语音条（可选，如 NapCat / LLOneBot）",
                Location = new Point(14, 84),
                AutoSize = true
            };

            Label lblUrl = new Label { Text = "OneBot HTTP 地址：", Location = new Point(14, 114), AutoSize = true };
            _txtOneBotUrl = new TextBox
            {
                Location = new Point(136, 111),
                Size = new Size(gw - 252, 24),
                Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right
            };

            Button btnTestOb = new Button
            {
                Text = "测试连接",
                Location = new Point(gw - 108, 110),
                Size = new Size(92, 26),
                Anchor = AnchorStyles.Top | AnchorStyles.Right
            };
            btnTestOb.Click += delegate
            {
                string msg;
                bool ok = ClientSender.TestOneBotConnection(_txtOneBotUrl.Text, _txtOneBotToken.Text, out msg);
                _lblOneBotStatus.Text = msg;
                _lblOneBotStatus.ForeColor = ok ? Color.FromArgb(7, 156, 80) : Color.FromArgb(204, 64, 64);
            };

            Label lblTok = new Label { Text = "Access Token(选填)：", Location = new Point(14, 144), AutoSize = true };
            _txtOneBotToken = new TextBox
            {
                Location = new Point(136, 141),
                Size = new Size(gw - 252, 24),
                Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right
            };

            _lblOneBotStatus = new Label
            {
                Location = new Point(14, 174),
                Size = new Size(gw - 28, 28),
                Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right,
                Font = new Font("Microsoft YaHei UI", 8f),
                ForeColor = Color.FromArgb(100, 110, 122)
            };

            grpQQ.Controls.AddRange(new Control[]
            {
                _rbQQNative, lblOff, _numQQMicX, _numQQMicY, _btnCalibrateQQ,
                _rbQQOneBot, lblUrl, _txtOneBotUrl, btnTestOb, lblTok, _txtOneBotToken, _lblOneBotStatus
            });
            scrollHost.Controls.Add(grpQQ);

            Controls.Add(scrollHost);
            Controls.Add(footer);
        }

        private void LoadValues()
        {
            _chkWeChatStrict.Checked = _cfg.WeChatStrictVoiceDetect;
            _chkQQSmart.Checked = _cfg.QQSmartChatAreaHook;
            _chkProcLoopback.Checked = _cfg.UseProcessLoopback;
            _chkPreferMp3.Checked = _cfg.PreferMp3ForFileSend;
            _chkAcousticFallback.Checked = _cfg.AllowAcousticFallback;
            _numSilence.Value = (decimal)Math.Max(0.6, Math.Min(4.0, _cfg.SilenceStopSeconds));

            if (string.Equals(_cfg.QQVoiceEngine, "onebot", StringComparison.OrdinalIgnoreCase)) _rbQQOneBot.Checked = true;
            else _rbQQNative.Checked = true;

            _numQQMicX.Value = Math.Max(40, Math.Min(700, _cfg.QQMicOffsetX));
            _numQQMicY.Value = Math.Max(4, Math.Min(100, _cfg.QQMicOffsetY));
            _txtOneBotUrl.Text = _cfg.OneBotBaseUrl ?? "";
            _txtOneBotToken.Text = _cfg.OneBotToken ?? "";
            _chkAutoStart.Checked = IsAutoStartEnabled();
            PopulateAudioDevices();
        }

        private void PopulateAudioDevices()
        {
            _cboVirtRender.Items.Clear();
            _cboVirtCapture.Items.Clear();
            _cboVirtRender.Items.Add("(自动检测 VB-Cable / VoiceMeeter)");
            _cboVirtCapture.Items.Add("(自动检测 VB-Cable / VoiceMeeter)");

            List<AudioDeviceInfo> renders = AudioEngine.ListDevices(false);
            List<AudioDeviceInfo> captures = AudioEngine.ListDevices(true);

            int selR = 0, selC = 0;
            for (int i = 0; i < renders.Count; i++)
            {
                _cboVirtRender.Items.Add(renders[i].Name);
                if (!string.IsNullOrEmpty(_cfg.VirtualRenderDeviceName) &&
                    string.Equals(renders[i].Name, _cfg.VirtualRenderDeviceName, StringComparison.OrdinalIgnoreCase))
                    selR = i + 1;
            }
            for (int i = 0; i < captures.Count; i++)
            {
                _cboVirtCapture.Items.Add(captures[i].Name);
                if (!string.IsNullOrEmpty(_cfg.VirtualCaptureDeviceName) &&
                    string.Equals(captures[i].Name, _cfg.VirtualCaptureDeviceName, StringComparison.OrdinalIgnoreCase))
                    selC = i + 1;
            }
            _cboVirtRender.SelectedIndex = selR;
            _cboVirtCapture.SelectedIndex = selC;

            AudioDeviceInfo r, c;
            if (AudioEngine.FindVirtualCablePair(_cfg, out r, out c))
            {
                _lblVirtStatus.Text = "✓ 已检测到虚拟声卡回路：" + r.Name + " → " + c.Name + "（可点「实测回路音量」验证）";
                _lblVirtStatus.ForeColor = Color.FromArgb(7, 156, 80);
            }
            else
            {
                _lblVirtStatus.Text = "⚠ 尚未检测到虚拟声卡 VB-Cable。点下方绿色按钮一键安装后，微信和 QQ 都能 100% 纯数字发真语音条！";
                _lblVirtStatus.ForeColor = Color.FromArgb(204, 112, 16);
            }
        }

        private void RunInstallVbCable()
        {
            _btnInstallVb.Enabled = false;
            _lblVirtStatus.Text = "正在下载免费虚拟声卡 VB-Cable (~1.5MB)，安装完成后会自动恢复你原本的耳机和麦克风...";
            _lblVirtStatus.ForeColor = Color.FromArgb(0, 120, 215);

            Thread t = new Thread(delegate()
            {
                SendOutcome res = ClientSender.DownloadAndLaunchVbCableInstaller(delegate(string msg)
                {
                    if (!IsDisposed && IsHandleCreated)
                        BeginInvoke((MethodInvoker)delegate { _lblVirtStatus.Text = msg; });
                });
                if (IsDisposed || !IsHandleCreated) return;
                BeginInvoke((MethodInvoker)delegate
                {
                    _btnInstallVb.Enabled = true;
                    _lblVirtStatus.Text = res.Message;
                    _lblVirtStatus.ForeColor = res.Ok ? Color.FromArgb(7, 156, 80) : Color.FromArgb(204, 64, 64);
                    PopulateAudioDevices();
                });
            });
            t.IsBackground = true;
            t.Start();
        }

        private void RunRestoreRealAudio()
        {
            string msg;
            bool ok = AudioEngine.RestoreNonVirtualDefaultDevices(out msg);
            _lblVirtStatus.Text = (ok ? "✓ " : "⚠ ") + msg;
            _lblVirtStatus.ForeColor = ok ? Color.FromArgb(7, 156, 80) : Color.FromArgb(204, 112, 16);
            PopulateAudioDevices();
        }

        private void RunLoopbackTest()
        {
            AppConfig tmp = new AppConfig
            {
                VirtualRenderDeviceName = _cboVirtRender.SelectedIndex > 0 ? Convert.ToString(_cboVirtRender.SelectedItem) : "",
                VirtualCaptureDeviceName = _cboVirtCapture.SelectedIndex > 0 ? Convert.ToString(_cboVirtCapture.SelectedItem) : ""
            };
            AudioDeviceInfo r, c;
            if (!AudioEngine.FindVirtualCablePair(tmp, out r, out c))
            {
                _lblVirtStatus.Text = "✕ 未检测到虚拟声卡回路，请先安装 VB-Cable 后点「刷新设备」。";
                _lblVirtStatus.ForeColor = Color.FromArgb(204, 64, 64);
                return;
            }

            _btnTestLoop.Enabled = false;
            _lblVirtStatus.Text = "正在实测回路：" + r.Name + " → " + c.Name + " ...";
            _lblVirtStatus.ForeColor = Color.FromArgb(0, 120, 215);

            Thread t = new Thread(delegate()
            {
                float peak;
                bool ok = AudioEngine.TestVirtualCableLoopback(r.Id, c.Id, out peak);
                if (IsDisposed || !IsHandleCreated) return;
                BeginInvoke((MethodInvoker)delegate
                {
                    _btnTestLoop.Enabled = true;
                    if (ok)
                    {
                        _lblVirtStatus.Text = string.Format("✓ 回路测试通过！实测回录峰值 {0:F3}，微信和 QQ 均可发送清晰真语音条！", peak);
                        _lblVirtStatus.ForeColor = Color.FromArgb(7, 156, 80);
                    }
                    else
                    {
                        _lblVirtStatus.Text = string.Format("✕ 回路测试失败（回录峰值 {0:F4} 接近静音），该设备无法传递声音，请改用 VB-Cable。", peak);
                        _lblVirtStatus.ForeColor = Color.FromArgb(204, 64, 64);
                    }
                });
            });
            t.IsBackground = true;
            t.SetApartmentState(ApartmentState.MTA);
            t.Start();
        }

        private void RunCalibrateQQMic()
        {
            MessageBox.Show(
                "点击「确定」后，请在 3 秒内把鼠标悬停到 QQ 聊天工具栏的 [🎤] 麦克风图标正中心（不要点击），程序会自动记录相对偏移，适配你当前 QQ 版本的任意窗口大小！",
                "校准 QQ 麦克风按钮位置",
                MessageBoxButtons.OK, MessageBoxIcon.Information);

            _btnCalibrateQQ.Enabled = false;
            _lblOneBotStatus.Text = "倒计时 3 秒：请把鼠标放到 QQ 工具栏的 [🎤] 图标上...";
            _lblOneBotStatus.ForeColor = Color.FromArgb(0, 120, 215);

            Thread t = new Thread(delegate()
            {
                Thread.Sleep(3000);
                int offX, offY;
                string detail;
                bool ok = ClientSender.CalibrateQQMicFromCursor(out offX, out offY, out detail);
                if (IsDisposed || !IsHandleCreated) return;
                BeginInvoke((MethodInvoker)delegate
                {
                    _btnCalibrateQQ.Enabled = true;
                    if (ok)
                    {
                        _numQQMicX.Value = Math.Max(40, Math.Min(700, offX));
                        _numQQMicY.Value = Math.Max(4, Math.Min(100, offY));
                        _lblOneBotStatus.Text = "✓ " + detail;
                        _lblOneBotStatus.ForeColor = Color.FromArgb(7, 156, 80);
                    }
                    else
                    {
                        _lblOneBotStatus.Text = "✕ " + detail;
                        _lblOneBotStatus.ForeColor = Color.FromArgb(204, 64, 64);
                    }
                });
            });
            t.IsBackground = true;
            t.Start();
        }

        private void SaveAndClose()
        {
            _cfg.WeChatStrictVoiceDetect = _chkWeChatStrict.Checked;
            _cfg.QQSmartChatAreaHook = _chkQQSmart.Checked;
            _cfg.UseProcessLoopback = _chkProcLoopback.Checked;
            _cfg.PreferMp3ForFileSend = _chkPreferMp3.Checked;
            _cfg.AllowAcousticFallback = _chkAcousticFallback.Checked;
            _cfg.SilenceStopSeconds = (double)_numSilence.Value;
            _cfg.VirtualRenderDeviceName = _cboVirtRender.SelectedIndex > 0 ? Convert.ToString(_cboVirtRender.SelectedItem) : "";
            _cfg.VirtualCaptureDeviceName = _cboVirtCapture.SelectedIndex > 0 ? Convert.ToString(_cboVirtCapture.SelectedItem) : "";
            _cfg.QQVoiceEngine = _rbQQOneBot.Checked ? "onebot" : "native";
            _cfg.QQMicOffsetX = (int)_numQQMicX.Value;
            _cfg.QQMicOffsetY = (int)_numQQMicY.Value;
            _cfg.OneBotBaseUrl = (_txtOneBotUrl.Text ?? "").Trim();
            _cfg.OneBotToken = (_txtOneBotToken.Text ?? "").Trim();
            _cfg.Save();

            SetAutoStart(_chkAutoStart.Checked);
            DialogResult = DialogResult.OK;
            Close();
        }

        public static bool IsAutoStartEnabled()
        {
            try
            {
                using (RegistryKey key = Registry.CurrentUser.OpenSubKey(RunRegKey, false))
                {
                    if (key == null) return false;
                    object val = key.GetValue(RunAppName);
                    return val != null && !string.IsNullOrEmpty(val.ToString());
                }
            }
            catch { return false; }
        }

        public static void SetAutoStart(bool enable)
        {
            try
            {
                using (RegistryKey key = Registry.CurrentUser.OpenSubKey(RunRegKey, true))
                {
                    if (key == null) return;
                    if (enable) key.SetValue(RunAppName, "\"" + Application.ExecutablePath + "\"");
                    else key.DeleteValue(RunAppName, false);
                }
            }
            catch { }
        }
    }
}
