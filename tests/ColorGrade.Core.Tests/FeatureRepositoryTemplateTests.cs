using System.IO;
using ColorGrade.Core.Models;
using ColorGrade.Core.Services;
using Xunit;

namespace ColorGrade.Core.Tests;

public sealed class FeatureRepositoryTemplateTests
{
    [Fact]
    public void TemplateFile_IsCreatedAutomatically_AndExcludedFromCustomList()
    {
        var tempRoot = Path.Combine(Path.GetTempPath(), $"ColorGradeTest_{Guid.NewGuid():N}");
        try
        {
            using var repo = new FeatureRepository(tempRoot);
            repo.ScanAndLoadAll();

            Assert.True(File.Exists(repo.TemplateFilePath));
            var customs = repo.GetByCategory(FeatureCategory.Custom);
            Assert.DoesNotContain(customs, d => d.FileName.StartsWith("_", StringComparison.Ordinal));
        }
        finally
        {
            if (Directory.Exists(tempRoot))
            {
                Directory.Delete(tempRoot, recursive: true);
            }
        }
    }

    [Fact]
    public void SaveCustomTemplate_AppliesPlaceholdersWhenCreatingFeature()
    {
        var tempRoot = Path.Combine(Path.GetTempPath(), $"ColorGradeTest_{Guid.NewGuid():N}");
        try
        {
            using var repo = new FeatureRepository(tempRoot);
            const string customTemplate = """
                /* @feature
                {
                  "id": "custom.{{ID}}",
                  "name": "{{NAME}}",
                  "description": "自訂模板測試",
                  "params": [
                    { "name": "Gain", "label": "增益", "type": "float", "default": 1.25, "min": 0.0, "max": 4.0 }
                  ]
                }
                */
                float4 Process(float2 uv)
                {
                    float4 c = SampleInput(uv);
                    c.rgb *= Gain;
                    return c;
                }
                """;

            Assert.Null(repo.ValidateTemplateSource(customTemplate));
            repo.SaveCustomTemplateSource(customTemplate);

            var created = repo.CreateCustomFeature("MyGlow", "我的光暈");
            Assert.Null(created.CompileError);
            Assert.Equal("custom.myglow", created.Id);
            Assert.Equal("我的光暈", created.Metadata.Name);
            Assert.Contains("Gain", created.RawSource);
            Assert.Single(created.Metadata.Params);
        }
        finally
        {
            if (Directory.Exists(tempRoot))
            {
                Directory.Delete(tempRoot, recursive: true);
            }
        }
    }

    [Fact]
    public void ResetCustomTemplateToDefault_ProducesValidCompilableTemplate()
    {
        var tempRoot = Path.Combine(Path.GetTempPath(), $"ColorGradeTest_{Guid.NewGuid():N}");
        try
        {
            using var repo = new FeatureRepository(tempRoot);
            repo.SaveCustomTemplateSource("broken template {{{");
            var restored = repo.ResetCustomTemplateToDefault();

            Assert.Contains("{{ID}}", restored);
            Assert.Contains("{{NAME}}", restored);
            Assert.Contains("IsOriginalInput()", restored);
            Assert.Null(repo.ValidateTemplateSource(restored));
        }
        finally
        {
            if (Directory.Exists(tempRoot))
            {
                Directory.Delete(tempRoot, recursive: true);
            }
        }
    }
}
