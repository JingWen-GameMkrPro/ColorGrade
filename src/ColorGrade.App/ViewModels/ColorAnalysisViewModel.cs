using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using ColorGrade.Core.Analysis;

namespace ColorGrade.App.ViewModels;

public sealed class ColorAnalysisViewModel : ObservableObject
{
    private readonly Dispatcher _dispatcher;
    private readonly object _pendingLock = new();

    private (int Width, int Height, byte[] Pixels)? _pendingFrame;
    private bool _workerRunning;
    private ColorAnalysisData? _latestData;

    private HistogramDisplayMode _histogramMode = HistogramDisplayMode.Luminosity;
    private bool _useLogScale;
    private WaveformDisplayMode _waveformMode = WaveformDisplayMode.LumaWaveform;

    private string _meanLumaText = "—";
    private string _stdDevLumaText = "—";
    private string _medianLumaText = "—";
    private string _meanRText = "—";
    private string _meanGText = "—";
    private string _meanBText = "—";
    private string _shadowClipText = "0.0%";
    private string _highlightClipText = "0.0%";
    private string _avgSaturationText = "—";
    private bool _hasShadowClip;
    private bool _hasHighlightClip;
    private string _sampledHintText = "—";

    public WriteableBitmap HistogramBitmap { get; }
    public WriteableBitmap WaveformBitmap { get; }
    public WriteableBitmap VectorscopeBitmap { get; }

    public HistogramDisplayMode HistogramMode
    {
        get => _histogramMode;
        set
        {
            if (SetProperty(ref _histogramMode, value))
            {
                OnPropertyChanged(nameof(IsHistogramLuma));
                OnPropertyChanged(nameof(IsHistogramRgbOverlay));
                OnPropertyChanged(nameof(IsHistogramRgbChannels));
                RedrawHistogramOnly();
            }
        }
    }

    public bool IsHistogramLuma
    {
        get => _histogramMode == HistogramDisplayMode.Luminosity;
        set { if (value) HistogramMode = HistogramDisplayMode.Luminosity; }
    }

    public bool IsHistogramRgbOverlay
    {
        get => _histogramMode == HistogramDisplayMode.RgbOverlay;
        set { if (value) HistogramMode = HistogramDisplayMode.RgbOverlay; }
    }

    public bool IsHistogramRgbChannels
    {
        get => _histogramMode == HistogramDisplayMode.RgbChannels;
        set { if (value) HistogramMode = HistogramDisplayMode.RgbChannels; }
    }

    public bool UseLogScale
    {
        get => _useLogScale;
        set
        {
            if (SetProperty(ref _useLogScale, value))
            {
                RedrawHistogramOnly();
            }
        }
    }

    public WaveformDisplayMode WaveformMode
    {
        get => _waveformMode;
        set
        {
            if (SetProperty(ref _waveformMode, value))
            {
                OnPropertyChanged(nameof(IsWaveformLuma));
                OnPropertyChanged(nameof(IsWaveformParade));
                RedrawWaveformOnly();
            }
        }
    }

    public bool IsWaveformLuma
    {
        get => _waveformMode == WaveformDisplayMode.LumaWaveform;
        set { if (value) WaveformMode = WaveformDisplayMode.LumaWaveform; }
    }

    public bool IsWaveformParade
    {
        get => _waveformMode == WaveformDisplayMode.RgbParade;
        set { if (value) WaveformMode = WaveformDisplayMode.RgbParade; }
    }

    public string MeanLumaText { get => _meanLumaText; private set => SetProperty(ref _meanLumaText, value); }
    public string StdDevLumaText { get => _stdDevLumaText; private set => SetProperty(ref _stdDevLumaText, value); }
    public string MedianLumaText { get => _medianLumaText; private set => SetProperty(ref _medianLumaText, value); }
    public string MeanRText { get => _meanRText; private set => SetProperty(ref _meanRText, value); }
    public string MeanGText { get => _meanGText; private set => SetProperty(ref _meanGText, value); }
    public string MeanBText { get => _meanBText; private set => SetProperty(ref _meanBText, value); }
    public string ShadowClipText { get => _shadowClipText; private set => SetProperty(ref _shadowClipText, value); }
    public string HighlightClipText { get => _highlightClipText; private set => SetProperty(ref _highlightClipText, value); }
    public string AvgSaturationText { get => _avgSaturationText; private set => SetProperty(ref _avgSaturationText, value); }
    public bool HasShadowClip { get => _hasShadowClip; private set => SetProperty(ref _hasShadowClip, value); }
    public bool HasHighlightClip { get => _hasHighlightClip; private set => SetProperty(ref _hasHighlightClip, value); }
    public string SampledHintText { get => _sampledHintText; private set => SetProperty(ref _sampledHintText, value); }

    public ColorAnalysisViewModel()
    {
        _dispatcher = Dispatcher.CurrentDispatcher;

        HistogramBitmap = new WriteableBitmap(
            ColorAnalysisService.DefaultHistogramWidth,
            ColorAnalysisService.DefaultHistogramHeight,
            96, 96, PixelFormats.Bgra32, null);

        WaveformBitmap = new WriteableBitmap(
            ColorAnalysisService.DefaultWaveformWidth,
            ColorAnalysisService.DefaultWaveformHeight,
            96, 96, PixelFormats.Bgra32, null);

        VectorscopeBitmap = new WriteableBitmap(
            ColorAnalysisService.DefaultVectorscopeSize,
            ColorAnalysisService.DefaultVectorscopeSize,
            96, 96, PixelFormats.Bgra32, null);
    }

    public void ScheduleAnalyze(int width, int height, byte[] bgraPixels)
    {
        if (width <= 0 || height <= 0 || bgraPixels.Length < width * height * 4)
        {
            Clear();
            return;
        }

        // Coalesce rapid updates so only the latest rendered frame is analyzed.
        bool shouldStartWorker = false;
        lock (_pendingLock)
        {
            _pendingFrame = (width, height, bgraPixels);
            if (!_workerRunning)
            {
                _workerRunning = true;
                shouldStartWorker = true;
            }
        }

        if (shouldStartWorker)
        {
            _ = Task.Run(RunAnalysisLoop);
        }
    }

    public void Clear()
    {
        _latestData = null;
        MeanLumaText = "—";
        StdDevLumaText = "—";
        MedianLumaText = "—";
        MeanRText = "—";
        MeanGText = "—";
        MeanBText = "—";
        ShadowClipText = "0.0%";
        HighlightClipText = "0.0%";
        AvgSaturationText = "—";
        HasShadowClip = false;
        HasHighlightClip = false;
        SampledHintText = "—";
    }

    private void RunAnalysisLoop()
    {
        while (true)
        {
            (int Width, int Height, byte[] Pixels) frame;
            lock (_pendingLock)
            {
                if (_pendingFrame is null)
                {
                    _workerRunning = false;
                    return;
                }
                frame = _pendingFrame.Value;
                _pendingFrame = null;
            }

            var data = ColorAnalysisService.Analyze(frame.Width, frame.Height, frame.Pixels);
            var histPixels = ColorAnalysisService.RenderHistogram(data, _histogramMode, _useLogScale);

            _dispatcher.BeginInvoke(() => ApplyAnalysisData(data, histPixels));
        }
    }

    private void ApplyAnalysisData(ColorAnalysisData data, byte[] histPixels)
    {
        _latestData = data;

        WriteBgra(HistogramBitmap, histPixels, ColorAnalysisService.DefaultHistogramWidth, ColorAnalysisService.DefaultHistogramHeight);
        RedrawWaveformOnly();
        WriteBgra(VectorscopeBitmap, data.VectorscopeBgra, data.VectorscopeSize, data.VectorscopeSize);

        MeanLumaText = $"{data.MeanLuma:0.0}";
        StdDevLumaText = $"{data.StdDevLuma:0.0}";
        MedianLumaText = $"{data.MedianLuma}";
        MeanRText = $"{data.MeanR:0.0}";
        MeanGText = $"{data.MeanG:0.0}";
        MeanBText = $"{data.MeanB:0.0}";
        ShadowClipText = $"{data.ShadowClipPercent:0.0}%";
        HighlightClipText = $"{data.HighlightClipPercent:0.0}%";
        AvgSaturationText = $"{data.AvgSaturationPercent:0.0}%";
        HasShadowClip = data.ShadowClipPercent > 0.5;
        HasHighlightClip = data.HighlightClipPercent > 0.5;
        SampledHintText = $"{data.SampledPixelCount:N0} px 取樣";
    }

    private void RedrawHistogramOnly()
    {
        if (_latestData is null) return;
        var histPixels = ColorAnalysisService.RenderHistogram(_latestData, _histogramMode, _useLogScale);
        WriteBgra(HistogramBitmap, histPixels, ColorAnalysisService.DefaultHistogramWidth, ColorAnalysisService.DefaultHistogramHeight);
    }

    private void RedrawWaveformOnly()
    {
        if (_latestData is null) return;
        var pixels = _waveformMode == WaveformDisplayMode.RgbParade
            ? _latestData.RgbParadeBgra
            : _latestData.LumaWaveformBgra;
        WriteBgra(WaveformBitmap, pixels, _latestData.WaveformWidth, _latestData.WaveformHeight);
    }

    private static void WriteBgra(WriteableBitmap bitmap, byte[] pixels, int width, int height)
    {
        if (pixels.Length < width * height * 4) return;
        bitmap.WritePixels(new Int32Rect(0, 0, width, height), pixels, width * 4, 0);
    }
}
