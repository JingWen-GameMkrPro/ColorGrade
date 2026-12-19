using System.Buffers.Binary;
using ColorGrade.Core.Models;

namespace ColorGrade.Core.Engine;

public readonly record struct ConstantBufferField(
    string Name,
    FeatureParamType Type,
    int OffsetBytes,
    int SizeBytes);

public sealed record ConstantBufferLayout(
    IReadOnlyList<ConstantBufferField> Fields,
    int TotalSizeBytes);

public static class ConstantBufferPacker
{
    public static int GetByteSize(FeatureParamType type) => type switch
    {
        FeatureParamType.Float => 4,
        FeatureParamType.Int => 4,
        FeatureParamType.Bool => 4, // HLSL bool in cbuffer is 4 bytes (0 or 1)
        FeatureParamType.Vec2 => 8,
        FeatureParamType.Color => 12,
        FeatureParamType.Vec3 => 12,
        _ => 4
    };

    /// <summary>
    /// Computes HLSL constant buffer packing following 16-byte register boundary rules.
    /// A field never straddles a 16-byte boundary.
    /// </summary>
    public static ConstantBufferLayout ComputeLayout(IReadOnlyList<FeatureParameterDef> parameters)
    {
        var fields = new List<ConstantBufferField>(parameters.Count);
        int offset = 0;

        foreach (var param in parameters)
        {
            int size = GetByteSize(param.Type);
            int remainingInRegister = 16 - (offset % 16);
            if (size > remainingInRegister)
            {
                offset += remainingInRegister;
            }

            fields.Add(new ConstantBufferField(param.Name, param.Type, offset, size));
            offset += size;
        }

        int totalSize = Math.Max(16, ((offset + 15) / 16) * 16);
        return new ConstantBufferLayout(fields, totalSize);
    }

    public static byte[] Pack(
        IReadOnlyList<FeatureParameterDef> parameters,
        IReadOnlyDictionary<string, object> values)
    {
        var layout = ComputeLayout(parameters);
        var buffer = new byte[layout.TotalSizeBytes];

        for (int i = 0; i < parameters.Count; i++)
        {
            var param = parameters[i];
            var field = layout.Fields[i];
            object rawVal = values.TryGetValue(param.Name, out var existing)
                ? existing
                : param.DefaultValue;

            var slice = buffer.AsSpan(field.OffsetBytes, field.SizeBytes);

            switch (param.Type)
            {
                case FeatureParamType.Float:
                    BinaryPrimitives.WriteSingleLittleEndian(slice, ToFloat(rawVal));
                    break;
                case FeatureParamType.Int:
                    BinaryPrimitives.WriteInt32LittleEndian(slice, ToInt(rawVal));
                    break;
                case FeatureParamType.Bool:
                    BinaryPrimitives.WriteInt32LittleEndian(slice, ToBool(rawVal) ? 1 : 0);
                    break;
                case FeatureParamType.Vec2:
                    var v2 = ToFloatArray(rawVal, 2);
                    BinaryPrimitives.WriteSingleLittleEndian(slice.Slice(0, 4), v2[0]);
                    BinaryPrimitives.WriteSingleLittleEndian(slice.Slice(4, 4), v2[1]);
                    break;
                case FeatureParamType.Color:
                case FeatureParamType.Vec3:
                    var v3 = ToFloatArray(rawVal, 3);
                    BinaryPrimitives.WriteSingleLittleEndian(slice.Slice(0, 4), v3[0]);
                    BinaryPrimitives.WriteSingleLittleEndian(slice.Slice(4, 4), v3[1]);
                    BinaryPrimitives.WriteSingleLittleEndian(slice.Slice(8, 4), v3[2]);
                    break;
            }
        }

        return buffer;
    }

    private static float ToFloat(object val) => val switch
    {
        float f => f,
        double d => (float)d,
        int i => i,
        bool b => b ? 1f : 0f,
        _ => Convert.ToSingle(val)
    };

    private static int ToInt(object val) => val switch
    {
        int i => i,
        double d => (int)Math.Round(d),
        float f => (int)Math.Round(f),
        bool b => b ? 1 : 0,
        _ => Convert.ToInt32(val)
    };

    private static bool ToBool(object val) => val switch
    {
        bool b => b,
        int i => i != 0,
        double d => Math.Abs(d) > 1e-6,
        float f => Math.Abs(f) > 1e-6f,
        _ => Convert.ToBoolean(val)
    };

    private static float[] ToFloatArray(object val, int expectedCount)
    {
        if (val is float[] arr && arr.Length >= expectedCount)
        {
            return arr;
        }
        return new float[expectedCount];
    }
}
