using System.Security.Cryptography;
using System.Text;
using Vortice.D3DCompiler;
using Vortice.Direct3D;

namespace ColorGrade.Core.Shaders;

public static class HlslCompilerService
{
    public static (byte[]? Bytecode, string? ErrorMessage) CompileVertexShader(
        string hlslSource,
        string sourceName,
        string entryPoint = "VSMain")
    {
        return Compile(hlslSource, sourceName, entryPoint, "vs_5_0");
    }

    public static (byte[]? Bytecode, string? ErrorMessage) CompilePixelShader(
        string hlslSource,
        string sourceName,
        string entryPoint = "PSMain")
    {
        return Compile(hlslSource, sourceName, entryPoint, "ps_5_0");
    }

    public static string ComputeBytecodeHash(byte[] bytecode)
    {
        return Convert.ToHexString(SHA256.HashData(bytecode));
    }

    private static unsafe (byte[]? Bytecode, string? ErrorMessage) Compile(
        string hlslSource,
        string sourceName,
        string entryPoint,
        string profile)
    {
        Blob? shaderBlob = null;
        Blob? errorBlob = null;

        try
        {
            byte[] utf8Bytes = Encoding.UTF8.GetBytes(hlslSource);
            SharpGen.Runtime.Result result;
            fixed (byte* srcPtr = utf8Bytes)
            {
                result = Compiler.Compile(
                    srcPtr,
                    (nuint)utf8Bytes.Length,
                    sourceName,
                    null!,
                    null!,
                    entryPoint,
                    profile,
                    ShaderFlags.OptimizationLevel3,
                    EffectFlags.None,
                    out shaderBlob,
                    out errorBlob);
            }

            if (result.Failure || shaderBlob is null)
            {
                string errText = errorBlob is not null
                    ? errorBlob.AsString()
                    : $"HLSL 編譯失敗 ({result})";
                return (null, errText.Trim());
            }

            return (shaderBlob!.AsBytes().ToArray(), null);
        }
        catch (Exception ex)
        {
            return (null, $"HLSL 編譯例外：{ex.Message}");
        }
        finally
        {
            errorBlob?.Dispose();
            shaderBlob?.Dispose();
        }
    }
}
