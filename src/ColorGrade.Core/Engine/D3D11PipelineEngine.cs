using System.Diagnostics;
using System.Runtime.InteropServices;
using ColorGrade.Core.Models;
using ColorGrade.Core.Shaders;
using Vortice.Direct3D;
using Vortice.Direct3D11;
using Vortice.DXGI;
using Vortice.Mathematics;
using static Vortice.Direct3D11.D3D11;

namespace ColorGrade.Core.Engine;

public sealed class D3D11PipelineEngine : IDisposable
{
    private readonly object _syncLock = new();
    private readonly ID3D11Device _device;
    private readonly ID3D11DeviceContext _context;
    private readonly ID3D11VertexShader _fullscreenVs;
    private readonly ID3D11PixelShader _srgbToLinearPs;
    private readonly ID3D11PixelShader _linearToSrgbPs;
    private readonly ID3D11SamplerState _linearSampler;
    private readonly ID3D11SamplerState _pointSampler;
    private readonly ID3D11RasterizerState _rasterizerState;
    private readonly ID3D11BlendState _opaqueBlendState;
    private readonly ID3D11Buffer _frameParamsBuffer;

    private readonly Dictionary<string, CachedPixelShader> _shaderCache = new(StringComparer.Ordinal);
    private ID3D11Buffer? _featureParamsBuffer;
    private int _featureParamsBufferSize;

    // Resolution-dependent GPU resources
    private int _width;
    private int _height;
    private ID3D11Texture2D? _sourceSrgbTex;
    private ID3D11ShaderResourceView? _sourceSrgbSrv;
    private ID3D11Texture2D? _linearOriginalTex;
    private ID3D11ShaderResourceView? _linearOriginalSrv;
    private ID3D11RenderTargetView? _linearOriginalRtv;
    private readonly ID3D11Texture2D?[] _pingTex = new ID3D11Texture2D?[2];
    private readonly ID3D11ShaderResourceView?[] _pingSrv = new ID3D11ShaderResourceView?[2];
    private readonly ID3D11RenderTargetView?[] _pingRtv = new ID3D11RenderTargetView?[2];
    private ID3D11Texture2D? _outputSrgbTex;
    private ID3D11RenderTargetView? _outputSrgbRtv;
    private ID3D11Texture2D? _stagingReadbackTex;

    private bool _disposed;

    public bool UsedWarpFallback { get; }
    public string FeatureLevelName { get; }
    public int ImageWidth => _width;
    public int ImageHeight => _height;

    public D3D11PipelineEngine()
    {
        FeatureLevel[] featureLevels =
        {
            FeatureLevel.Level_11_0,
            FeatureLevel.Level_10_1,
            FeatureLevel.Level_10_0
        };

        var result = D3D11CreateDevice(
            adapter: null,
            driverType: DriverType.Hardware,
            flags: DeviceCreationFlags.None,
            featureLevels: featureLevels,
            device: out var device,
            featureLevel: out var selectedLevel,
            immediateContext: out var context);

        if (result.Failure || device is null || context is null)
        {
            result = D3D11CreateDevice(
                adapter: null,
                driverType: DriverType.Warp,
                flags: DeviceCreationFlags.None,
                featureLevels: featureLevels,
                device: out device,
                featureLevel: out selectedLevel,
                immediateContext: out context);

            if (result.Failure || device is null || context is null)
            {
                throw new InvalidOperationException($"無法初始化 Direct3D 11 裝置（硬體與 WARP 皆失敗）：{result}");
            }

            UsedWarpFallback = true;
        }

        _device = device;
        _context = context;
        FeatureLevelName = selectedLevel.ToString();

        _fullscreenVs = CreateRequiredVertexShader(BuiltinPipelineShaders.FullscreenVertexShader, "FullscreenVS.hlsl");
        _srgbToLinearPs = CreateRequiredPixelShader(BuiltinPipelineShaders.SrgbToLinearPixelShader, "SrgbToLinearPS.hlsl");
        _linearToSrgbPs = CreateRequiredPixelShader(BuiltinPipelineShaders.LinearToSrgbPixelShader, "LinearToSrgbPS.hlsl");

        _linearSampler = _device.CreateSamplerState(new SamplerDescription
        {
            Filter = Filter.MinMagMipLinear,
            AddressU = TextureAddressMode.Clamp,
            AddressV = TextureAddressMode.Clamp,
            AddressW = TextureAddressMode.Clamp,
            MaxLOD = float.MaxValue
        });

        _pointSampler = _device.CreateSamplerState(new SamplerDescription
        {
            Filter = Filter.MinMagMipPoint,
            AddressU = TextureAddressMode.Clamp,
            AddressV = TextureAddressMode.Clamp,
            AddressW = TextureAddressMode.Clamp,
            MaxLOD = float.MaxValue
        });

        _rasterizerState = _device.CreateRasterizerState(new RasterizerDescription
        {
            FillMode = FillMode.Solid,
            CullMode = CullMode.None,
            DepthClipEnable = false
        });

        var blendDesc = new BlendDescription();
        blendDesc.RenderTarget[0] = new RenderTargetBlendDescription
        {
            BlendEnable = false,
            RenderTargetWriteMask = ColorWriteEnable.All
        };
        _opaqueBlendState = _device.CreateBlendState(blendDesc);

        _frameParamsBuffer = _device.CreateBuffer(new BufferDescription
        {
            ByteWidth = (uint)Marshal.SizeOf<FrameParamsConstants>(),
            Usage = ResourceUsage.Dynamic,
            BindFlags = BindFlags.ConstantBuffer,
            CPUAccessFlags = CpuAccessFlags.Write
        });
    }

    public unsafe void SetSourceImage(ImageData image)
    {
        ArgumentNullException.ThrowIfNull(image);
        if (image.Width <= 0 || image.Height <= 0)
        {
            throw new ArgumentException("影像解析度必須大於 0。", nameof(image));
        }

        int expectedBytes = image.Width * image.Height * 4;
        if (image.BgraPixels.Length < expectedBytes)
        {
            throw new ArgumentException("影像像素資料長度不足。", nameof(image));
        }

        lock (_syncLock)
        {
            ThrowIfDisposed();
            EnsureResolutionResources(image.Width, image.Height);

            uint rowPitch = (uint)(image.Width * 4);
            fixed (byte* pixelPtr = image.BgraPixels)
            {
                _context.UpdateSubresource(_sourceSrgbTex!, 0, null, (IntPtr)pixelPtr, rowPitch, 0);
            }

            // Convert sRGB BGRA8 source -> Linear RGBA16F original texture once.
            UnbindShaderResources();
            _context.OMSetRenderTargets(Array.Empty<ID3D11RenderTargetView>());
            SetupCommonPipelineState();
            _context.OMSetRenderTargets(_linearOriginalRtv!);
            _context.PSSetShader(_srgbToLinearPs);
            _context.PSSetShaderResource(0, _sourceSrgbSrv!);
            _context.Draw(3, 0);
            UnbindShaderResources();
            _context.OMSetRenderTargets(Array.Empty<ID3D11RenderTargetView>());
        }
    }

    public unsafe PipelineRenderResult Render(
        IReadOnlyList<FeatureNode> nodes,
        IReadOnlyDictionary<string, FeatureDefinition> definitions,
        bool showOriginalOnly = false)
    {
        lock (_syncLock)
        {
            ThrowIfDisposed();
            if (_width <= 0 || _height <= 0 || _linearOriginalSrv is null)
            {
                return new PipelineRenderResult
                {
                    Width = 0,
                    Height = 0,
                    BgraPixels = Array.Empty<byte>(),
                    RenderTimeMs = 0,
                    UsedWarpFallback = UsedWarpFallback
                };
            }

            var sw = Stopwatch.StartNew();
            var nodeErrors = new Dictionary<Guid, string>();

            SetupCommonPipelineState();
            ID3D11ShaderResourceView currentPrevSrv = _linearOriginalSrv;
            int currentPrevPingIndex = -1;
            int passIndex = 0;

            if (!showOriginalOnly)
            {
                foreach (var node in nodes)
                {
                    if (!node.Enabled)
                    {
                        continue;
                    }

                    if (!definitions.TryGetValue(node.DefinitionId, out var def))
                    {
                        nodeErrors[node.InstanceId] = $"找不到 Feature 定義：{node.DefinitionId}";
                        continue;
                    }

                    if (!string.IsNullOrEmpty(def.CompileError) || def.CompiledBytecode is null || def.BytecodeHash is null)
                    {
                        nodeErrors[node.InstanceId] = def.CompileError ?? "Shader 尚未成功編譯。";
                        continue;
                    }

                    var ps = GetOrCreatePixelShader(def.Id, def.CompiledBytecode, def.BytecodeHash);
                    bool inputIsOriginal = node.InputSource == InputSourceMode.OriginalImage;
                    var inputSrv = inputIsOriginal ? _linearOriginalSrv : currentPrevSrv;
                    int destPingIndex = currentPrevPingIndex == 0 ? 1 : 0;

                    UnbindShaderResources();
                    _context.OMSetRenderTargets(_pingRtv[destPingIndex]!);

                    UpdateFrameParamsBuffer(new FrameParamsConstants
                    {
                        ImageSizeX = _width,
                        ImageSizeY = _height,
                        TexelSizeX = 1f / _width,
                        TexelSizeY = 1f / _height,
                        InputIsOriginal = inputIsOriginal ? 1 : 0,
                        PassIndex = passIndex
                    });

                    var packedParams = ConstantBufferPacker.Pack(def.Metadata.Params, node.ParameterValues);
                    UpdateFeatureParamsBuffer(packedParams);

                    _context.PSSetShader(ps);
                    _context.PSSetConstantBuffer(0, _frameParamsBuffer);
                    _context.PSSetConstantBuffer(1, _featureParamsBuffer!);
                    _context.PSSetShaderResource(0, inputSrv);
                    _context.PSSetShaderResource(1, _linearOriginalSrv);
                    _context.PSSetShaderResource(2, currentPrevSrv);
                    _context.Draw(3, 0);

                    // Unbind RTV and SRVs before next pass to avoid D3D11 resource hazards.
                    UnbindShaderResources();
                    _context.OMSetRenderTargets(Array.Empty<ID3D11RenderTargetView>());

                    currentPrevSrv = _pingSrv[destPingIndex]!;
                    currentPrevPingIndex = destPingIndex;
                    passIndex++;
                }
            }

            // Final pass: Linear RGBA16F -> sRGB BGRA8 output texture
            UnbindShaderResources();
            _context.OMSetRenderTargets(_outputSrgbRtv!);
            _context.PSSetShader(_linearToSrgbPs);
            _context.PSSetShaderResource(0, currentPrevSrv);
            _context.Draw(3, 0);
            UnbindShaderResources();
            _context.OMSetRenderTargets(Array.Empty<ID3D11RenderTargetView>());

            // Copy to CPU-readable staging texture and read back row-by-row (respecting RowPitch)
            _context.CopyResource(_stagingReadbackTex!, _outputSrgbTex!);
            var outputBytes = new byte[_width * _height * 4];
            var mapped = _context.Map(_stagingReadbackTex!, 0, MapMode.Read, Vortice.Direct3D11.MapFlags.None);
            try
            {
                int tightRowBytes = _width * 4;
                byte* srcBase = (byte*)mapped.DataPointer;
                fixed (byte* dstBase = outputBytes)
                {
                    for (int y = 0; y < _height; y++)
                    {
                        Buffer.MemoryCopy(
                            srcBase + (long)y * mapped.RowPitch,
                            dstBase + (long)y * tightRowBytes,
                            tightRowBytes,
                            tightRowBytes);
                    }
                }
            }
            finally
            {
                _context.Unmap(_stagingReadbackTex!, 0);
            }

            sw.Stop();
            return new PipelineRenderResult
            {
                Width = _width,
                Height = _height,
                BgraPixels = outputBytes,
                RenderTimeMs = sw.Elapsed.TotalMilliseconds,
                UsedWarpFallback = UsedWarpFallback,
                NodeErrors = nodeErrors
            };
        }
    }

    public void EvictShaderCache(string definitionId)
    {
        lock (_syncLock)
        {
            if (_shaderCache.Remove(definitionId, out var cached))
            {
                cached.Shader.Dispose();
            }
        }
    }

    public void EvictAllShaderCaches()
    {
        lock (_syncLock)
        {
            foreach (var cached in _shaderCache.Values)
            {
                cached.Shader.Dispose();
            }
            _shaderCache.Clear();
        }
    }

    private void SetupCommonPipelineState()
    {
        _context.IASetPrimitiveTopology(PrimitiveTopology.TriangleList);
        _context.IASetInputLayout(null);
        _context.VSSetShader(_fullscreenVs);
        _context.RSSetState(_rasterizerState);
        _context.RSSetViewport(0, 0, _width, _height);
        _context.OMSetBlendState(_opaqueBlendState);
        _context.PSSetSampler(0, _linearSampler);
        _context.PSSetSampler(1, _pointSampler);
    }

    private void UnbindShaderResources()
    {
        _context.PSSetShaderResources(0, new ID3D11ShaderResourceView[] { null!, null!, null! });
    }

    private unsafe void UpdateFrameParamsBuffer(FrameParamsConstants constants)
    {
        var mapped = _context.Map(_frameParamsBuffer, 0, MapMode.WriteDiscard, Vortice.Direct3D11.MapFlags.None);
        try
        {
            *(FrameParamsConstants*)mapped.DataPointer = constants;
        }
        finally
        {
            _context.Unmap(_frameParamsBuffer, 0);
        }
    }

    private unsafe void UpdateFeatureParamsBuffer(byte[] data)
    {
        int requiredSize = Math.Max(16, ((data.Length + 15) / 16) * 16);
        if (_featureParamsBuffer is null || _featureParamsBufferSize < requiredSize)
        {
            _featureParamsBuffer?.Dispose();
            _featureParamsBuffer = _device.CreateBuffer(new BufferDescription
            {
                ByteWidth = (uint)requiredSize,
                Usage = ResourceUsage.Dynamic,
                BindFlags = BindFlags.ConstantBuffer,
                CPUAccessFlags = CpuAccessFlags.Write
            });
            _featureParamsBufferSize = requiredSize;
        }

        var mapped = _context.Map(_featureParamsBuffer, 0, MapMode.WriteDiscard, Vortice.Direct3D11.MapFlags.None);
        try
        {
            fixed (byte* src = data)
            {
                Buffer.MemoryCopy(src, (void*)mapped.DataPointer, requiredSize, data.Length);
            }
        }
        finally
        {
            _context.Unmap(_featureParamsBuffer, 0);
        }
    }

    private ID3D11PixelShader GetOrCreatePixelShader(string definitionId, byte[] bytecode, string bytecodeHash)
    {
        if (_shaderCache.TryGetValue(definitionId, out var existing))
        {
            if (existing.BytecodeHash == bytecodeHash)
            {
                return existing.Shader;
            }
            existing.Shader.Dispose();
            _shaderCache.Remove(definitionId);
        }

        var shader = _device.CreatePixelShader(bytecode);
        _shaderCache[definitionId] = new CachedPixelShader(bytecodeHash, shader);
        return shader;
    }

    private void EnsureResolutionResources(int width, int height)
    {
        if (_width == width && _height == height && _linearOriginalTex is not null)
        {
            return;
        }

        ReleaseResolutionResources();
        _width = width;
        _height = height;

        _sourceSrgbTex = _device.CreateTexture2D(new Texture2DDescription
        {
            Width = (uint)width,
            Height = (uint)height,
            MipLevels = 1,
            ArraySize = 1,
            Format = Format.B8G8R8A8_UNorm,
            SampleDescription = new SampleDescription(1, 0),
            Usage = ResourceUsage.Default,
            BindFlags = BindFlags.ShaderResource
        });
        _sourceSrgbSrv = _device.CreateShaderResourceView(_sourceSrgbTex);

        var hdrDesc = new Texture2DDescription
        {
            Width = (uint)width,
            Height = (uint)height,
            MipLevels = 1,
            ArraySize = 1,
            Format = Format.R16G16B16A16_Float,
            SampleDescription = new SampleDescription(1, 0),
            Usage = ResourceUsage.Default,
            BindFlags = BindFlags.ShaderResource | BindFlags.RenderTarget
        };

        _linearOriginalTex = _device.CreateTexture2D(hdrDesc);
        _linearOriginalSrv = _device.CreateShaderResourceView(_linearOriginalTex);
        _linearOriginalRtv = _device.CreateRenderTargetView(_linearOriginalTex);

        for (int i = 0; i < 2; i++)
        {
            _pingTex[i] = _device.CreateTexture2D(hdrDesc);
            _pingSrv[i] = _device.CreateShaderResourceView(_pingTex[i]!);
            _pingRtv[i] = _device.CreateRenderTargetView(_pingTex[i]!);
        }

        _outputSrgbTex = _device.CreateTexture2D(new Texture2DDescription
        {
            Width = (uint)width,
            Height = (uint)height,
            MipLevels = 1,
            ArraySize = 1,
            Format = Format.B8G8R8A8_UNorm,
            SampleDescription = new SampleDescription(1, 0),
            Usage = ResourceUsage.Default,
            BindFlags = BindFlags.RenderTarget
        });
        _outputSrgbRtv = _device.CreateRenderTargetView(_outputSrgbTex);

        _stagingReadbackTex = _device.CreateTexture2D(new Texture2DDescription
        {
            Width = (uint)width,
            Height = (uint)height,
            MipLevels = 1,
            ArraySize = 1,
            Format = Format.B8G8R8A8_UNorm,
            SampleDescription = new SampleDescription(1, 0),
            Usage = ResourceUsage.Staging,
            BindFlags = BindFlags.None,
            CPUAccessFlags = CpuAccessFlags.Read
        });
    }

    private void ReleaseResolutionResources()
    {
        _stagingReadbackTex?.Dispose();
        _stagingReadbackTex = null;
        _outputSrgbRtv?.Dispose();
        _outputSrgbRtv = null;
        _outputSrgbTex?.Dispose();
        _outputSrgbTex = null;

        for (int i = 0; i < 2; i++)
        {
            _pingRtv[i]?.Dispose();
            _pingRtv[i] = null;
            _pingSrv[i]?.Dispose();
            _pingSrv[i] = null;
            _pingTex[i]?.Dispose();
            _pingTex[i] = null;
        }

        _linearOriginalRtv?.Dispose();
        _linearOriginalRtv = null;
        _linearOriginalSrv?.Dispose();
        _linearOriginalSrv = null;
        _linearOriginalTex?.Dispose();
        _linearOriginalTex = null;

        _sourceSrgbSrv?.Dispose();
        _sourceSrgbSrv = null;
        _sourceSrgbTex?.Dispose();
        _sourceSrgbTex = null;
    }

    private ID3D11VertexShader CreateRequiredVertexShader(string source, string name)
    {
        var (bytecode, error) = HlslCompilerService.CompileVertexShader(source, name);
        if (bytecode is null)
        {
            throw new InvalidOperationException($"內建 Vertex Shader 編譯失敗 ({name})：{error}");
        }
        return _device.CreateVertexShader(bytecode);
    }

    private ID3D11PixelShader CreateRequiredPixelShader(string source, string name)
    {
        var (bytecode, error) = HlslCompilerService.CompilePixelShader(source, name);
        if (bytecode is null)
        {
            throw new InvalidOperationException($"內建 Pixel Shader 編譯失敗 ({name})：{error}");
        }
        return _device.CreatePixelShader(bytecode);
    }

    private void ThrowIfDisposed()
    {
        if (_disposed)
        {
            throw new ObjectDisposedException(nameof(D3D11PipelineEngine));
        }
    }

    public void Dispose()
    {
        lock (_syncLock)
        {
            if (_disposed) return;
            _disposed = true;

            foreach (var cached in _shaderCache.Values)
            {
                cached.Shader.Dispose();
            }
            _shaderCache.Clear();

            ReleaseResolutionResources();
            _featureParamsBuffer?.Dispose();
            _frameParamsBuffer.Dispose();
            _opaqueBlendState.Dispose();
            _rasterizerState.Dispose();
            _pointSampler.Dispose();
            _linearSampler.Dispose();
            _linearToSrgbPs.Dispose();
            _srgbToLinearPs.Dispose();
            _fullscreenVs.Dispose();
            _context.Dispose();
            _device.Dispose();
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct FrameParamsConstants
    {
        public float ImageSizeX;
        public float ImageSizeY;
        public float TexelSizeX;
        public float TexelSizeY;
        public int InputIsOriginal;
        public int PassIndex;
        public float Pad0;
        public float Pad1;
    }

    private sealed record CachedPixelShader(string BytecodeHash, ID3D11PixelShader Shader);
}
