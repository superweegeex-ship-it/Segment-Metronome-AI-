using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Media;
using System.Text;
using System.Windows.Forms;
using System.Xml;
using System.Runtime.InteropServices;
using LiveSplit.Model;
using LiveSplit.UI;
using LiveSplit.UI.Components;

namespace SegmentMetronome
{
    public sealed class SegmentMetronomeComponent : LogicComponent
    {
        private readonly LiveSplitState state;
        private int segmentIndex;
        private double triggerSeconds = 23.3;
        private double durationSeconds = 10.0;
        private int beatsPerMinute = 120;
        private TimingMethod timingMethod = TimingMethod.GameTime;
        private bool muteAudioDuringMetronome = true;
        private bool muteWholeOutputFallback;
        private bool useAudioFile;
        private bool loopAudioFile;
        private bool playbackFailed;
        private string audioFilePath = string.Empty;
        private string audioEndpointId;
        private SoundPlayer metronomePlayer;
        private MemoryStream metronomeStream;
        private int playingBpm;
        private AudioMuteSession audioMuteSession;
        private string audioFileAlias;
        private bool audioFileOpen;
        private DateTime nextAudioStatusCheck;

        public SegmentMetronomeComponent(LiveSplitState state) { this.state = state; }
        public override string ComponentName => "Segment Metronome";

        public override Control GetSettingsControl(LayoutMode mode)
        {
            var panel = new TableLayoutPanel { AutoSize = true, ColumnCount = 2, Padding = new Padding(8) };
            panel.Controls.Add(new Label { Text = "Segment", AutoSize = true, Anchor = AnchorStyles.Left }, 0, 0);
            var segments = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 220 };
            foreach (var segment in state.Run) segments.Items.Add(segment.Name);
            if (segments.Items.Count > 0) segments.SelectedIndex = Math.Max(0, Math.Min(segmentIndex, segments.Items.Count - 1));
            panel.Controls.Add(segments, 1, 0);
            panel.Controls.Add(new Label { Text = "Start at (seconds)", AutoSize = true, Anchor = AnchorStyles.Left }, 0, 1);
            var seconds = new NumericUpDown { DecimalPlaces = 1, Increment = 0.1M, Minimum = 0, Maximum = 36000, Width = 100, Value = (decimal)triggerSeconds };
            panel.Controls.Add(seconds, 1, 1);
            panel.Controls.Add(new Label { Text = "Duration (seconds)", AutoSize = true, Anchor = AnchorStyles.Left }, 0, 2);
            var duration = new NumericUpDown { DecimalPlaces = 1, Increment = 0.1M, Minimum = 0.1M, Maximum = 36000, Width = 100, Value = (decimal)durationSeconds };
            panel.Controls.Add(duration, 1, 2);
            panel.Controls.Add(new Label { Text = "Tempo (BPM)", AutoSize = true, Anchor = AnchorStyles.Left }, 0, 3);
            var bpm = new NumericUpDown { Minimum = 20, Maximum = 999, Value = beatsPerMinute, Width = 100 };
            panel.Controls.Add(bpm, 1, 3);
            panel.Controls.Add(new Label { Text = "Timing", AutoSize = true, Anchor = AnchorStyles.Left }, 0, 4);
            var timing = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 140 };
            timing.Items.Add("Game Time"); timing.Items.Add("Real Time"); timing.SelectedIndex = timingMethod == TimingMethod.RealTime ? 1 : 0;
            panel.Controls.Add(timing, 1, 4);
            panel.Controls.Add(new Label { Text = "Audio device", AutoSize = true, Anchor = AnchorStyles.Left }, 0, 5);
            var audioDevices = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 260, DisplayMember = "Name" };
            var availableDevices = AudioDeviceControl.GetOutputDevices();
            foreach (var device in availableDevices) audioDevices.Items.Add(device);
            int selectedDevice = -1;
            for (int i = 0; i < audioDevices.Items.Count; i++)
                if (string.Equals(((AudioDeviceInfo)audioDevices.Items[i]).Id, audioEndpointId, StringComparison.OrdinalIgnoreCase)) selectedDevice = i;
            if (selectedDevice < 0 && audioDevices.Items.Count > 0) selectedDevice = 0;
            if (selectedDevice >= 0)
            {
                audioDevices.SelectedIndex = selectedDevice;
                audioEndpointId = ((AudioDeviceInfo)audioDevices.Items[selectedDevice]).Id;
            }
            panel.Controls.Add(audioDevices, 1, 5);
            var muteAudio = new CheckBox { Text = "Mute Line In monitoring during metronome", AutoSize = true, Checked = muteAudioDuringMetronome };
            panel.Controls.Add(muteAudio, 0, 6);
            panel.SetColumnSpan(muteAudio, 2);
            var fallbackAudio = new CheckBox { Text = "If Line In control is unavailable, mute the whole output device (may also silence the metronome)", AutoSize = true, Checked = muteWholeOutputFallback };
            panel.Controls.Add(fallbackAudio, 0, 7);
            panel.SetColumnSpan(fallbackAudio, 2);
            panel.Controls.Add(new Label { Text = "Playback", AutoSize = true, Anchor = AnchorStyles.Left }, 0, 8);
            var playbackMode = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 160 };
            playbackMode.Items.Add("Metronome"); playbackMode.Items.Add("Audio file");
            playbackMode.SelectedIndex = useAudioFile ? 1 : 0;
            panel.Controls.Add(playbackMode, 1, 8);
            panel.Controls.Add(new Label { Text = "Audio file (WAV or MP3)", AutoSize = true, Anchor = AnchorStyles.Left }, 0, 9);
            var fileRow = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = Padding.Empty };
            var filePath = new TextBox { Width = 250, Text = audioFilePath };
            var browse = new Button { Text = "Browse…", AutoSize = true };
            fileRow.Controls.Add(filePath); fileRow.Controls.Add(browse);
            panel.Controls.Add(fileRow, 1, 9);
            var loopFile = new CheckBox { Text = "Loop audio file until duration ends", AutoSize = true, Checked = loopAudioFile };
            panel.Controls.Add(loopFile, 0, 10);
            panel.SetColumnSpan(loopFile, 2);
            segments.SelectedIndexChanged += (s, e) => { if (segments.SelectedIndex >= 0) { segmentIndex = segments.SelectedIndex; StopMetronome(); } };
            seconds.ValueChanged += (s, e) => { triggerSeconds = (double)seconds.Value; StopMetronome(); };
            duration.ValueChanged += (s, e) => { durationSeconds = (double)duration.Value; StopMetronome(); };
            bpm.ValueChanged += (s, e) => beatsPerMinute = (int)bpm.Value;
            timing.SelectedIndexChanged += (s, e) => { timingMethod = timing.SelectedIndex == 1 ? TimingMethod.RealTime : TimingMethod.GameTime; StopMetronome(); };
            audioDevices.SelectedIndexChanged += (s, e) => { var selected = audioDevices.SelectedItem as AudioDeviceInfo; audioEndpointId = selected == null ? null : selected.Id; StopMetronome(); };
            muteAudio.CheckedChanged += (s, e) => { muteAudioDuringMetronome = muteAudio.Checked; StopMetronome(); };
            fallbackAudio.CheckedChanged += (s, e) => { muteWholeOutputFallback = fallbackAudio.Checked; StopMetronome(); };
            Action updateAudioFileControls = () => { filePath.Enabled = browse.Enabled = loopFile.Enabled = playbackMode.SelectedIndex == 1; };
            playbackMode.SelectedIndexChanged += (s, e) => { useAudioFile = playbackMode.SelectedIndex == 1; updateAudioFileControls(); StopMetronome(); };
            filePath.TextChanged += (s, e) => { audioFilePath = filePath.Text; StopMetronome(); };
            loopFile.CheckedChanged += (s, e) => { loopAudioFile = loopFile.Checked; StopMetronome(); };
            browse.Click += (s, e) =>
            {
                using (var dialog = new OpenFileDialog { Title = "Choose a sound file", Filter = "Audio files (*.wav;*.mp3)|*.wav;*.mp3|WAV files (*.wav)|*.wav|MP3 files (*.mp3)|*.mp3", CheckFileExists = true })
                {
                    if (!string.IsNullOrEmpty(audioFilePath)) dialog.FileName = audioFilePath;
                    if (dialog.ShowDialog(panel) == DialogResult.OK) filePath.Text = dialog.FileName;
                }
            };
            updateAudioFileControls();
            return panel;
        }

        public override XmlNode GetSettings(XmlDocument document)
        {
            var root = document.CreateElement("SegmentMetronome");
            Add(document, root, "SegmentIndex", segmentIndex.ToString(CultureInfo.InvariantCulture));
            Add(document, root, "TriggerSeconds", triggerSeconds.ToString(CultureInfo.InvariantCulture));
            Add(document, root, "DurationSeconds", durationSeconds.ToString(CultureInfo.InvariantCulture));
            Add(document, root, "BeatsPerMinute", beatsPerMinute.ToString(CultureInfo.InvariantCulture));
            Add(document, root, "TimingMethod", timingMethod.ToString());
            Add(document, root, "MuteAudioDuringMetronome", muteAudioDuringMetronome.ToString(CultureInfo.InvariantCulture));
            Add(document, root, "MuteWholeOutputFallback", muteWholeOutputFallback.ToString(CultureInfo.InvariantCulture));
            Add(document, root, "AudioEndpointId", audioEndpointId ?? string.Empty);
            Add(document, root, "UseAudioFile", useAudioFile.ToString(CultureInfo.InvariantCulture));
            Add(document, root, "AudioFilePath", audioFilePath ?? string.Empty);
            Add(document, root, "LoopAudioFile", loopAudioFile.ToString(CultureInfo.InvariantCulture));
            return root;
        }

        public override void SetSettings(XmlNode settings)
        {
            int.TryParse(settings["SegmentIndex"]?.InnerText, out segmentIndex);
            if (double.TryParse(settings["TriggerSeconds"]?.InnerText, NumberStyles.Float, CultureInfo.InvariantCulture, out var seconds)) triggerSeconds = Math.Max(0, seconds);
            if (double.TryParse(settings["DurationSeconds"]?.InnerText, NumberStyles.Float, CultureInfo.InvariantCulture, out var duration)) durationSeconds = Math.Max(0.1, duration);
            if (int.TryParse(settings["BeatsPerMinute"]?.InnerText, out var bpm)) beatsPerMinute = Math.Max(20, Math.Min(999, bpm));
            if (Enum.TryParse(settings["TimingMethod"]?.InnerText, out TimingMethod method)) timingMethod = method;
            if (bool.TryParse(settings["MuteAudioDuringMetronome"]?.InnerText, out var muteAudio)) muteAudioDuringMetronome = muteAudio;
            if (bool.TryParse(settings["MuteWholeOutputFallback"]?.InnerText, out var fallbackMute)) muteWholeOutputFallback = fallbackMute;
            audioEndpointId = settings["AudioEndpointId"]?.InnerText;
            if (bool.TryParse(settings["UseAudioFile"]?.InnerText, out var useFile)) useAudioFile = useFile;
            audioFilePath = settings["AudioFilePath"]?.InnerText ?? string.Empty;
            if (bool.TryParse(settings["LoopAudioFile"]?.InnerText, out var loopFile)) loopAudioFile = loopFile;
        }

        public override void Update(IInvalidator invalidator, LiveSplitState state, float width, float height, LayoutMode mode)
        {
            if (state.CurrentSplitIndex != segmentIndex || segmentIndex < 0 || segmentIndex >= state.Run.Count || state.CurrentPhase == TimerPhase.NotRunning || state.CurrentPhase == TimerPhase.Ended)
            { StopMetronome(); return; }
            if (state.CurrentPhase == TimerPhase.Paused) { StopMetronome(); return; }
            var current = state.CurrentTime[timingMethod];
            if (!current.HasValue) { StopMetronome(); return; }
            var previousValue = segmentIndex == 0 ? (TimeSpan?)TimeSpan.Zero : state.Run[segmentIndex - 1].SplitTime[timingMethod];
            if (!previousValue.HasValue) { StopMetronome(); return; }
            var previous = previousValue.Value;
            var elapsed = current.Value - previous;
            if (elapsed.TotalSeconds < triggerSeconds)
            {
                StopMetronome();
                return;
            }
            if (elapsed.TotalSeconds >= triggerSeconds + durationSeconds)
            {
                StopMetronome();
                return;
            }
            if (playbackFailed) return;
            if (useAudioFile)
            {
                if (!audioFileOpen) StartAudioFile();
                else if (loopAudioFile && DateTime.UtcNow >= nextAudioStatusCheck) CheckAndRestartAudioFile();
                return;
            }
            if (metronomePlayer == null || playingBpm != beatsPerMinute)
            {
                StopBeep();
                StartMetronome();
            }
        }

        public override void Dispose() { StopMetronome(); }
        private static void Add(XmlDocument doc, XmlElement root, string name, string value)
        { var node = doc.CreateElement(name); node.InnerText = value; root.AppendChild(node); }

        private void StartMetronome()
        {
            try
            {
                const int sampleRate = 48000;
                const int toneMs = 40;
                const int frequency = 1200;
                const short amplitude = 8000;
                int periodSamples = (int)Math.Round(sampleRate * 60.0 / beatsPerMinute);
                int toneSamples = Math.Min(sampleRate * toneMs / 1000, periodSamples);
                var stream = new MemoryStream(44 + periodSamples * 2);
                using (var writer = new BinaryWriter(stream, System.Text.Encoding.ASCII, true))
                {
                    writer.Write(System.Text.Encoding.ASCII.GetBytes("RIFF"));
                    writer.Write(36 + periodSamples * 2);
                    writer.Write(System.Text.Encoding.ASCII.GetBytes("WAVEfmt "));
                    writer.Write(16);
                    writer.Write((short)1); // PCM
                    writer.Write((short)1); // mono
                    writer.Write(sampleRate);
                    writer.Write(sampleRate * 2);
                    writer.Write((short)2);
                    writer.Write((short)16);
                    writer.Write(System.Text.Encoding.ASCII.GetBytes("data"));
                    writer.Write(periodSamples * 2);
                    int fadeSamples = sampleRate / 500; // 2 ms edge fade to avoid a click
                    for (int i = 0; i < periodSamples; i++)
                    {
                        double envelope = i < toneSamples
                            ? Math.Min(1.0, Math.Min((double)i / fadeSamples, (double)(toneSamples - 1 - i) / fadeSamples))
                            : 0.0;
                        short sample = (short)(amplitude * envelope * Math.Sin(2.0 * Math.PI * frequency * i / sampleRate));
                        writer.Write(sample);
                    }
                }
                stream.Position = 0;
                metronomeStream = stream;
                metronomePlayer = new SoundPlayer(stream);
                metronomePlayer.Load();
                BeginAudioMute();
                playingBpm = beatsPerMinute;
                metronomePlayer.PlayLooping();
            }
            catch
            {
                playbackFailed = true;
                StopBeep();
                if (audioMuteSession != null) { audioMuteSession.Dispose(); audioMuteSession = null; }
            }
        }

        private void StartAudioFile()
        {
            if (string.IsNullOrWhiteSpace(audioFilePath) || !File.Exists(audioFilePath))
            { playbackFailed = true; return; }
            string extension = Path.GetExtension(audioFilePath).ToLowerInvariant();
            string type = extension == ".wav" ? "waveaudio" : extension == ".mp3" ? "mpegvideo" : null;
            if (type == null) { playbackFailed = true; return; }
            audioFileAlias = "SegmentMetronome_" + Guid.NewGuid().ToString("N");
            string command = "open \"" + audioFilePath + "\" type " + type + " alias " + audioFileAlias;
            if (SendMci(command) != 0) { playbackFailed = true; audioFileAlias = null; return; }
            audioFileOpen = true;
            string playCommand = "play " + audioFileAlias + (loopAudioFile ? " repeat" : string.Empty);
            int playResult = SendMci(playCommand);
            if (playResult != 0 && loopAudioFile)
            {
                SendMci("stop " + audioFileAlias);
                playCommand = "play " + audioFileAlias;
                playResult = SendMci(playCommand);
            }
            if (playResult != 0)
            { StopAudioFile(); playbackFailed = true; return; }
            nextAudioStatusCheck = DateTime.UtcNow.AddMilliseconds(100);
            BeginAudioMute();
        }

        private void CheckAndRestartAudioFile()
        {
            nextAudioStatusCheck = DateTime.UtcNow.AddMilliseconds(100);
            var response = new StringBuilder(64);
            if (mciSendString("status " + audioFileAlias + " mode", response, response.Capacity, IntPtr.Zero) != 0) return;
            if (!string.Equals(response.ToString().Trim(), "stopped", StringComparison.OrdinalIgnoreCase)) return;
            if (SendMci("play " + audioFileAlias + " from 0") != 0)
            {
                StopMetronome();
                playbackFailed = true;
            }
        }

        private void BeginAudioMute()
        {
            if (muteAudioDuringMetronome && audioMuteSession == null)
                audioMuteSession = AudioDeviceControl.Mute(audioEndpointId, muteWholeOutputFallback);
        }

        private void StopMetronome()
        {
            StopBeep();
            StopAudioFile();
            playbackFailed = false;
            if (audioMuteSession != null)
            {
                audioMuteSession.Dispose();
                audioMuteSession = null;
            }
        }

        private void StopBeep()
        {
            if (metronomePlayer != null)
            {
                metronomePlayer.Stop();
                metronomePlayer.Dispose();
                metronomePlayer = null;
            }
            if (metronomeStream != null)
            {
                metronomeStream.Dispose();
                metronomeStream = null;
            }
            playingBpm = 0;
        }

        private void StopAudioFile()
        {
            if (!audioFileOpen || string.IsNullOrEmpty(audioFileAlias)) return;
            SendMci("stop " + audioFileAlias);
            SendMci("close " + audioFileAlias);
            audioFileOpen = false;
            audioFileAlias = null;
        }

        private static int SendMci(string command)
        { return mciSendString(command, null, 0, IntPtr.Zero); }

        [DllImport("winmm.dll", EntryPoint = "mciSendStringW", CharSet = CharSet.Unicode)]
        private static extern int mciSendString(string command, StringBuilder returnValue, int returnLength, IntPtr callback);
    }
}
