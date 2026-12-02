using GaiaDesktop.Shared.Services.Audio;
using System;
using System.IO;
using System.Threading.Tasks;
using Windows.Devices.Enumeration;
using Windows.Media.Capture;
using Windows.Media.Devices;
using Windows.Media.MediaProperties;
using Windows.Storage.Streams;

namespace GaiaDesktop.Services.WinUI.Audio
{
    public sealed class AudioRecorderService : IAudioRecorderService, IDisposable
    {
        private InMemoryRandomAccessStream? _audioStream;
        private MediaCapture? _mediaCapture;
        private bool _isRecording;

        public async Task InitializeMediaCapture()
        {
            if (_mediaCapture != null) return;

            var devices = await DeviceInformation.FindAllAsync(DeviceClass.AudioCapture);
            if (devices.Count == 0)
            {
                throw new InvalidOperationException("No microphone is available.");
            }

            var capture = new MediaCapture();
            try
            {
                await capture.InitializeAsync(new MediaCaptureInitializationSettings
                {
                    MediaCategory = MediaCategory.Speech,
                    StreamingCaptureMode = StreamingCaptureMode.Audio
                });
                _mediaCapture = capture;
            }
            catch (UnauthorizedAccessException ex)
            {
                capture.Dispose();
                throw new InvalidOperationException("Microphone access is denied. Enable microphone access in Windows Settings.", ex);
            }
            catch
            {
                capture.Dispose();
                throw;
            }
        }

        public async Task RecordAudio()
        {
            if (_isRecording) return;

            await InitializeMediaCapture();
            var inputDevices = await DeviceInformation.FindAllAsync(MediaDevice.GetAudioCaptureSelector());
            if (inputDevices.Count == 0)
            {
                throw new InvalidOperationException("No microphone is available.");
            }

            _audioStream?.Dispose();
            _audioStream = new InMemoryRandomAccessStream();
            try
            {
                await _mediaCapture!.StartRecordToStreamAsync(
                    MediaEncodingProfile.CreateMp3(AudioEncodingQuality.High),
                    _audioStream);
                _isRecording = true;
            }
            catch
            {
                _audioStream.Dispose();
                _audioStream = null;
                throw;
            }
        }

        public async Task<Stream> StopRecordingAudio()
        {
            if (!_isRecording || _mediaCapture == null || _audioStream == null)
            {
                throw new InvalidOperationException("No audio recording is in progress.");
            }

            try
            {
                await _mediaCapture.StopRecordAsync();
                _audioStream.Seek(0);
                return _audioStream.AsStreamForRead();
            }
            finally
            {
                _isRecording = false;
            }
        }

        public void Dispose()
        {
            _audioStream?.Dispose();
            _audioStream = null;
            _mediaCapture?.Dispose();
            _mediaCapture = null;
            _isRecording = false;
        }
    }
}
