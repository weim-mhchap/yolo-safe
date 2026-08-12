using System.Diagnostics;
using Microsoft.ML.OnnxRuntime;
using YoloSafe.Core.Abstractions;
using YoloSafe.Core.Configuration;
using YoloSafe.Core.Models;
using YoloSafe.Infrastructure.Inference.Decoders;

namespace YoloSafe.Infrastructure.Inference;

/// <summary>Runs one validated fixed model with ONNX Runtime and decodes its YOLOX output.</summary>
public sealed class OnnxDetectionModel : IDetectionModel<RgbImageFrame>, IDisposable
{
    private readonly FixedModelDescriptor _descriptor;
    private readonly InferenceOptions _options;
    private readonly InferenceSession? _session;
    private readonly ImageTensorPreprocessor _preprocessor;
    private readonly YoloXDecoder _decoder;
    private readonly YolosDecoder _yolosDecoder = new();
    private readonly Yolo26Decoder _yolo26Decoder = new();
    private InferenceHealth _health;
    private bool _disposed;

    public OnnxDetectionModel(
        FixedModelDescriptor descriptor,
        InferenceOptions options,
        InferenceSessionFactory? sessionFactory = null,
        ImageTensorPreprocessor? preprocessor = null,
        YoloXDecoder? decoder = null)
    {
        _descriptor = descriptor ?? throw new ArgumentNullException(nameof(descriptor));
        _options = options ?? throw new ArgumentNullException(nameof(options));
        _preprocessor = preprocessor ?? new ImageTensorPreprocessor();
        _decoder = decoder ?? new YoloXDecoder();

        var result = (sessionFactory ?? new InferenceSessionFactory()).Create(descriptor.ModelPath, options);
        _session = result.Session;
        _health = result.Health;
    }

    public string Purpose => _descriptor.Manifest.Purpose;

    public string Version => _descriptor.Manifest.Version;

    public InferenceHealth Health => _health;

    public ValueTask<IReadOnlyList<Detection>> DetectAsync(
        RgbImageFrame frame,
        CancellationToken cancellationToken)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_session is null)
        {
            throw new InvalidOperationException(_health.Reason);
        }

        cancellationToken.ThrowIfCancellationRequested();
        var stopwatch = Stopwatch.StartNew();
        try
        {
            using var image = _preprocessor.Preprocess(frame, _descriptor.Manifest.Input);
            cancellationToken.ThrowIfCancellationRequested();

            using var input = OrtValue.CreateTensorValueFromMemory<float>(
                OrtMemoryInfo.DefaultInstance,
                image.Tensor,
                image.Dimensions.Select(Convert.ToInt64).ToArray());
            var inputs = new Dictionary<string, OrtValue>(StringComparer.Ordinal)
            {
                [_descriptor.Manifest.Input.Name] = input
            };
            using var runOptions = new RunOptions();
            using var cancellationRegistration = cancellationToken.Register(() => runOptions.Terminate = true);
            using var outputs = _session.Run(runOptions, inputs, [_descriptor.Manifest.Output.Name]);
            cancellationToken.ThrowIfCancellationRequested();

            var output = outputs[0];
            var dimensions = output.GetTensorTypeAndShape().Shape;
            if (!FixedModelLoader.DimensionsMatch(_descriptor.Manifest.Output.Dimensions, dimensions.Select(Convert.ToInt32).ToArray()) ||
                dimensions.Length != 3)
            {
                throw new InvalidDataException("The runtime ONNX output shape differs from the validated manifest contract.");
            }

            var rows = checked((int)dimensions[1]);
            var columns = checked((int)dimensions[2]);
            var outputData = output.GetTensorDataAsSpan<float>();
            IReadOnlyList<Detection> detections = _descriptor.Manifest.Decoder.ToUpperInvariant() switch
            {
                "YOLOS" => _yolosDecoder.Decode(
                    outputData, rows, columns, _descriptor.Labels, image.Map,
                    _options.ConfidenceThreshold, _options.NonMaximumSuppressionThreshold),
                "YOLO26" => _yolo26Decoder.Decode(
                    outputData, rows, columns, _descriptor.Labels, image.Map,
                    _options.ConfidenceThreshold),
                _ => _decoder.Decode(
                    outputData, rows, columns, _descriptor.Labels, image.Map,
                    _options.ConfidenceThreshold, _options.NonMaximumSuppressionThreshold,
                    _descriptor.Manifest.Output.Strides)
            };
            stopwatch.Stop();
            _health = _health with { IsAvailable = true, Latency = stopwatch.Elapsed };
            return ValueTask.FromResult(detections);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception) when (cancellationToken.IsCancellationRequested)
        {
            throw new OperationCanceledException(cancellationToken);
        }
        catch (Exception exception)
        {
            stopwatch.Stop();
            _health = _health with
            {
                IsAvailable = false,
                Reason = $"Inference failed ({exception.GetType().Name}).",
                Latency = stopwatch.Elapsed
            };
            throw;
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }
        _disposed = true;
        _session?.Dispose();
    }
}
