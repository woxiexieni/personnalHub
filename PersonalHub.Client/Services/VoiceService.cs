using Plugin.Maui.Audio;

namespace PersonalHub.Client.Services
{
    /// <summary>
    /// 语音消息（R45）：录音 + 播放两件事，纯本地能力，不依赖网络。
    ///
    /// 为什么不做 App 内自动转写：
    ///   项目锁 MAUI 8 / CommunityToolkit.Maui 8.0.1，该版本没有"从音频文件转文字"的 API
    ///   （RecognizeAsync 是 9.x 才有，升 9 会强拉 Maui.Controls 9 与本项目 8.0.100 冲突）；
    ///   它只有 ListenAsync 实时听写——Android 上弹 Google 语音界面、和录音抢麦克风、国内服务不可用。
    ///   所以"语音配文字"这一环交给输入法的语音转文字（用户本来就有这习惯），
    ///   App 只保证：录音能录、气泡能放、文字能存、能同步。绝不让 AI 拿到编出来的话。
    /// </summary>
    public sealed class VoiceService
    {
        private readonly IAudioManager _audio;

        private IAudioRecorder? _recorder;
        private string? _recordingPath;
        private long _recordStartMs;

        public VoiceService(IAudioManager audio)
        {
            _audio = audio;
        }

        public bool IsRecording => _recorder?.IsRecording == true;

        /// <summary>请求麦克风权限，开始录音到 AppDataDirectory 下的临时文件。</summary>
        public async Task<bool> StartRecordingAsync()
        {
            if (IsRecording) return true;

            var status = await Permissions.RequestAsync<Permissions.Microphone>();
            if (status != PermissionStatus.Granted) return false;

            try
            {
                _recorder = _audio.CreateRecorder();
                if (!_recorder.CanRecordAudio) return false;

                string dir = Path.Combine(FileSystem.AppDataDirectory, "voice_tmp");
                Directory.CreateDirectory(dir);
                _recordingPath = Path.Combine(dir, $"{Guid.NewGuid():N}.m4a");

                await _recorder.StartAsync(_recordingPath);
                _recordStartMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
                return true;
            }
            catch
            {
                _recorder = null;
                _recordingPath = null;
                return false;
            }
        }

        /// <summary>停止录音，返回（音频字节, 时长毫秒）。读临时文件后即删。</summary>
        public async Task<(byte[] Audio, long DurationMs)> StopRecordingAsync()
        {
            byte[] audio = Array.Empty<byte>();
            long durationMs = 0;
            if (_recorder is not null && _recordingPath is not null)
            {
                try
                {
                    if (_recorder.IsRecording)
                    {
                        var source = await _recorder.StopAsync();
                        await using (var stream = source.GetAudioStream())
                        using (var ms = new MemoryStream())
                        {
                            if (stream.CanSeek) stream.Position = 0;
                            await stream.CopyToAsync(ms);
                            audio = ms.ToArray();
                        }
                    }
                    durationMs = await ProbeDurationMsAsync(audio);
                }
                catch { /* 录音坏了也不能让界面崩 */ }
                finally
                {
                    TryDelete(_recordingPath);
                    _recorder = null;
                    _recordingPath = null;
                }
            }
            if (durationMs <= 0)
                durationMs = Math.Max(0, DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() - _recordStartMs);
            return (audio, durationMs);
        }

        /// <summary>用音频字节喂给 player 读真实时长（秒→毫秒）。读不出来返回 0。</summary>
        private async Task<long> ProbeDurationMsAsync(byte[] audio)
        {
            if (audio.Length == 0) return 0;
            try
            {
                IAudioPlayer? player = null;
                await Task.Run(() => player = _audio.CreatePlayer(new MemoryStream(audio)));
                if (player is null) return 0;
                double sec = player.Duration;
                player.Stop();
                return sec > 0 && sec < 3600 ? (long)(sec * 1000) : 0;
            }
            catch { return 0; }
        }

        /// <summary>播放一段语音（气泡点击）。onEnded 用于复位图标。</summary>
        public async Task PlayAsync(byte[] audio, Action? onEnded = null)
        {
            if (audio.Length == 0) return;
            try
            {
                var player = _audio.CreatePlayer(new MemoryStream(audio));
                if (onEnded is not null)
                    player.PlaybackEnded += (_, _) => onEnded();
                player.Play();
                await Task.CompletedTask;
            }
            catch { /* 播放失败就当没点，不打扰 */ }
        }

        private static void TryDelete(string path)
        {
            try { if (File.Exists(path)) File.Delete(path); } catch { }
        }
    }
}
