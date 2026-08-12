using System.Security.Cryptography;

namespace YoloSafe.Infrastructure.Tests.Inference;

internal sealed class InferenceTestModel : IDisposable
{
    public InferenceTestModel()
    {
        Root = Path.Combine(Path.GetTempPath(), "YoloSafeInferenceTests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Root);
    }

    public string Root { get; }

    public string CreatePackage(string purpose = "PersonPhone", Action<ManifestFixture>? configure = null)
    {
        var directoryName = purpose switch
        {
            "PersonPhone" => "PersonPhone",
            "SafetyHelmet" => "SafetyHelmet",
            _ => purpose
        };
        var package = Path.Combine(Root, directoryName);
        Directory.CreateDirectory(package);

        var modelBytes = CreateIdentityModel([1, 3, 2, 2]);
        File.WriteAllBytes(Path.Combine(package, "model.onnx"), modelBytes);
        File.WriteAllText(Path.Combine(package, "labels.txt"), "person\nphone\n");
        File.WriteAllText(Path.Combine(package, "LICENSE.txt"), "Apache-2.0 test fixture");

        var fixture = new ManifestFixture
        {
            Purpose = purpose,
            Sha256 = Convert.ToHexString(SHA256.HashData(modelBytes)).ToLowerInvariant()
        };
        configure?.Invoke(fixture);
        File.WriteAllText(Path.Combine(package, "manifest.json"), fixture.ToJson());
        return package;
    }

    public string WriteIdentityModel(int[] dimensions)
    {
        var path = Path.Combine(Root, "identity.onnx");
        File.WriteAllBytes(path, CreateIdentityModel(dimensions));
        return path;
    }

    public string WriteYoloXConstantModel()
    {
        var path = Path.Combine(Root, "yolox-constant.onnx");
        File.WriteAllBytes(path, CreateYoloXConstantModel());
        return path;
    }

    public void Dispose()
    {
        if (Directory.Exists(Root))
        {
            Directory.Delete(Root, recursive: true);
        }
    }

    private static byte[] CreateIdentityModel(int[] dimensions)
    {
        var shape = Message(writer =>
        {
            foreach (var dimension in dimensions)
            {
                WriteMessage(writer, 1, Message(dim => WriteVarintField(dim, 1, (ulong)dimension)));
            }
        });
        var tensorType = Message(writer =>
        {
            WriteVarintField(writer, 1, 1); // FLOAT
            WriteMessage(writer, 2, shape);
        });
        byte[] ValueInfo(string name) => Message(writer =>
        {
            WriteString(writer, 1, name);
            WriteMessage(writer, 2, Message(type => WriteMessage(type, 1, tensorType)));
        });
        var node = Message(writer =>
        {
            WriteString(writer, 1, "input");
            WriteString(writer, 2, "output");
            WriteString(writer, 4, "Identity");
        });
        var graph = Message(writer =>
        {
            WriteMessage(writer, 1, node);
            WriteString(writer, 2, "identity_graph");
            WriteMessage(writer, 11, ValueInfo("input"));
            WriteMessage(writer, 12, ValueInfo("output"));
        });

        return Message(writer =>
        {
            WriteVarintField(writer, 1, 9); // IR_VERSION_2023_5_5
            WriteString(writer, 2, "YoloSafe.Tests");
            WriteMessage(writer, 7, graph);
            WriteMessage(writer, 8, Message(opset => WriteVarintField(opset, 2, 13)));
        });
    }

    private static byte[] CreateYoloXConstantModel()
    {
        var inputType = TensorType([1, 3, 16, 16]);
        var outputType = TensorType([1, 4, 7]);
        var values = Enumerable.Repeat(-20f, 28).ToArray();
        values[0] = .5f;
        values[1] = .5f;
        values[2] = 0f;
        values[3] = 0f;
        values[4] = .9f;
        values[5] = .8f;
        values[6] = .2f;
        var tensor = Message(writer =>
        {
            WriteVarintField(writer, 1, 1);
            WriteVarintField(writer, 1, 4);
            WriteVarintField(writer, 1, 7);
            WriteVarintField(writer, 2, 1); // FLOAT
            WritePackedFloats(writer, 4, values);
            WriteString(writer, 8, "detections");
        });
        byte[] ValueInfo(string name, byte[] type) => Message(writer =>
        {
            WriteString(writer, 1, name);
            WriteMessage(writer, 2, Message(valueType => WriteMessage(valueType, 1, type)));
        });
        var attribute = Message(writer =>
        {
            WriteString(writer, 1, "value");
            WriteMessage(writer, 5, tensor);
            WriteVarintField(writer, 20, 4); // TENSOR
        });
        var node = Message(writer =>
        {
            WriteString(writer, 2, "output");
            WriteString(writer, 4, "Constant");
            WriteMessage(writer, 5, attribute);
        });
        var graph = Message(writer =>
        {
            WriteMessage(writer, 1, node);
            WriteString(writer, 2, "yolox_constant_graph");
            WriteMessage(writer, 11, ValueInfo("input", inputType));
            WriteMessage(writer, 12, ValueInfo("output", outputType));
        });
        return Message(writer =>
        {
            WriteVarintField(writer, 1, 9);
            WriteString(writer, 2, "YoloSafe.Tests");
            WriteMessage(writer, 7, graph);
            WriteMessage(writer, 8, Message(opset => WriteVarintField(opset, 2, 13)));
        });
    }

    private static byte[] TensorType(int[] dimensions)
    {
        var shape = Message(writer =>
        {
            foreach (var dimension in dimensions)
            {
                WriteMessage(writer, 1, Message(dim => WriteVarintField(dim, 1, (ulong)dimension)));
            }
        });
        return Message(writer =>
        {
            WriteVarintField(writer, 1, 1);
            WriteMessage(writer, 2, shape);
        });
    }

    private static byte[] Message(Action<MemoryStream> write)
    {
        using var stream = new MemoryStream();
        write(stream);
        return stream.ToArray();
    }

    private static void WriteString(Stream stream, int field, string value) =>
        WriteMessage(stream, field, System.Text.Encoding.UTF8.GetBytes(value));

    private static void WriteMessage(Stream stream, int field, byte[] value)
    {
        WriteVarint(stream, (ulong)((field << 3) | 2));
        WriteVarint(stream, (ulong)value.Length);
        stream.Write(value);
    }

    private static void WriteVarintField(Stream stream, int field, ulong value)
    {
        WriteVarint(stream, (ulong)(field << 3));
        WriteVarint(stream, value);
    }

    private static void WritePackedFloats(Stream stream, int field, IReadOnlyList<float> values)
    {
        WriteVarint(stream, (ulong)((field << 3) | 2));
        WriteVarint(stream, (ulong)(values.Count * sizeof(float)));
        Span<byte> buffer = stackalloc byte[sizeof(float)];
        foreach (var value in values)
        {
            System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(buffer, BitConverter.SingleToInt32Bits(value));
            stream.Write(buffer);
        }
    }

    private static void WriteVarint(Stream stream, ulong value)
    {
        while (value >= 0x80)
        {
            stream.WriteByte((byte)(value | 0x80));
            value >>= 7;
        }
        stream.WriteByte((byte)value);
    }
}

internal sealed class ManifestFixture
{
    public string Purpose { get; set; } = "PersonPhone";
    public string Name { get; set; } = "fixture";
    public string Version { get; set; } = "1.0.0";
    public string ModelFile { get; set; } = "model.onnx";
    public string LabelsFile { get; set; } = "labels.txt";
    public string LicenseFile { get; set; } = "LICENSE.txt";
    public string Sha256 { get; set; } = string.Empty;
    public string Decoder { get; set; } = "YOLOX";
    public string ValidationStatus { get; set; } = "Reviewed";
    public string Source { get; set; } = "test fixture";
    public string InputName { get; set; } = "input";
    public int InputWidth { get; set; } = 2;
    public int InputHeight { get; set; } = 2;
    public string OutputName { get; set; } = "output";
    public int[] OutputDimensions { get; set; } = [1, 3, 2, 2];

    public string ToJson() => System.Text.Json.JsonSerializer.Serialize(new
    {
        purpose = Purpose,
        name = Name,
        version = Version,
        modelFile = ModelFile,
        labelsFile = LabelsFile,
        licenseFile = LicenseFile,
        sha256 = Sha256,
        decoder = Decoder,
        validationStatus = ValidationStatus,
        source = Source,
        input = new
        {
            name = InputName,
            width = InputWidth,
            height = InputHeight,
            layout = "NCHW",
            colorOrder = "RGB",
            scale = 1f / 255,
            mean = new[] { 0f, 0f, 0f },
            std = new[] { 1f, 1f, 1f }
        },
        output = new
        {
            name = OutputName,
            dimensions = OutputDimensions,
            strides = new[] { 8, 16, 32 }
        }
    });
}
