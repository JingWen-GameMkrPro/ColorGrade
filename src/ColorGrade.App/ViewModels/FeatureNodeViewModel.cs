using System.Collections.ObjectModel;
using ColorGrade.Core.Models;

namespace ColorGrade.App.ViewModels;

public sealed class FeatureNodeViewModel : ObservableObject
{
    private FeatureDefinition _definition;
    private int _stepIndex;
    private bool _enabled = true;
    private InputSourceMode _inputSource = InputSourceMode.PreviousOutput;
    private string? _compileError;

    public Guid InstanceId { get; } = Guid.NewGuid();
    public string DefinitionId => _definition.Id;
    public FeatureDefinition Definition => _definition;
    public string DisplayName => _definition.Metadata.Name;
    public string FileName => _definition.FileName;
    public string Description => _definition.Metadata.Description;
    public bool IsBuiltIn => _definition.Category == FeatureCategory.BuiltIn;
    public string CategoryBadge => IsBuiltIn ? "內建" : "自定義";

    public int StepIndex
    {
        get => _stepIndex;
        set => SetProperty(ref _stepIndex, value);
    }

    public bool Enabled
    {
        get => _enabled;
        set
        {
            if (SetProperty(ref _enabled, value))
            {
                OnPropertyChanged(nameof(CardOpacity));
                StateChanged?.Invoke(this, EventArgs.Empty);
            }
        }
    }

    public double CardOpacity => _enabled ? 1.0 : 0.56;

    public InputSourceMode InputSource
    {
        get => _inputSource;
        set
        {
            if (SetProperty(ref _inputSource, value))
            {
                OnPropertyChanged(nameof(IsOriginalInput));
                OnPropertyChanged(nameof(InputSourceTooltip));
                InputSourceChangedByUser?.Invoke(this, value);
                StateChanged?.Invoke(this, EventArgs.Empty);
            }
        }
    }

    public void ApplyInputSourceFromDefinition(InputSourceMode mode)
    {
        if (SetProperty(ref _inputSource, mode, nameof(InputSource)))
        {
            OnPropertyChanged(nameof(IsOriginalInput));
            OnPropertyChanged(nameof(InputSourceTooltip));
        }
    }

    public bool IsOriginalInput
    {
        get => _inputSource == InputSourceMode.OriginalImage;
        set => InputSource = value ? InputSourceMode.OriginalImage : InputSourceMode.PreviousOutput;
    }

    public string InputSourceTooltip => _inputSource == InputSourceMode.OriginalImage
        ? "輸入來源：原始影像（點擊切換為上一個 Feature 的輸出）"
        : "輸入來源：上一個 Feature 的輸出（點擊切換為原始影像）";

    public string? CompileError
    {
        get => _compileError;
        set
        {
            if (SetProperty(ref _compileError, value))
            {
                OnPropertyChanged(nameof(HasCompileError));
            }
        }
    }

    public bool HasCompileError => !string.IsNullOrWhiteSpace(_compileError);

    public ObservableCollection<FeatureParamViewModel> Parameters { get; } = new();
    public bool HasParameters => Parameters.Count > 0;

    public RelayCommand ResetAllParamsCommand { get; }
    public RelayCommand EditShaderCommand { get; }
    public RelayCommand OpenExternalEditorCommand { get; }
    public RelayCommand RemoveCommand { get; }

    public event EventHandler? StateChanged;
    public event EventHandler<InputSourceMode>? InputSourceChangedByUser;
    public event EventHandler? EditRequested;
    public event EventHandler? ExternalEditRequested;
    public event EventHandler? RemoveRequested;

    public FeatureNodeViewModel(FeatureDefinition definition, int stepIndex)
    {
        _definition = definition;
        _stepIndex = stepIndex;
        _inputSource = definition.Metadata.DefaultInputSource;
        _compileError = definition.CompileError;

        ResetAllParamsCommand = new RelayCommand(() =>
        {
            foreach (var p in Parameters)
            {
                p.ResetToDefault();
            }
        });
        EditShaderCommand = new RelayCommand(() => EditRequested?.Invoke(this, EventArgs.Empty));
        OpenExternalEditorCommand = new RelayCommand(() => ExternalEditRequested?.Invoke(this, EventArgs.Empty));
        RemoveCommand = new RelayCommand(() => RemoveRequested?.Invoke(this, EventArgs.Empty));

        RebuildParameters(preserveValues: null);
    }

    public void UpdateDefinition(FeatureDefinition newDefinition)
    {
        var existingValues = new Dictionary<string, object>(StringComparer.Ordinal);
        foreach (var param in Parameters)
        {
            existingValues[param.Name] = param.GetBoxedValue();
        }

        _definition = newDefinition;
        CompileError = newDefinition.CompileError;

        OnPropertyChanged(nameof(Definition));
        OnPropertyChanged(nameof(DisplayName));
        OnPropertyChanged(nameof(FileName));
        OnPropertyChanged(nameof(Description));
        OnPropertyChanged(nameof(IsBuiltIn));
        OnPropertyChanged(nameof(CategoryBadge));

        if (newDefinition.Metadata.HasExplicitInputSource)
        {
            ApplyInputSourceFromDefinition(newDefinition.Metadata.DefaultInputSource);
        }

        if (string.IsNullOrEmpty(newDefinition.CompileError) || newDefinition.Metadata.Params.Count > 0)
        {
            RebuildParameters(existingValues);
        }
    }

    public FeatureNode ToModel()
    {
        var values = new Dictionary<string, object>(StringComparer.Ordinal);
        foreach (var param in Parameters)
        {
            values[param.Name] = param.GetBoxedValue();
        }

        return new FeatureNode
        {
            InstanceId = InstanceId,
            DefinitionId = DefinitionId,
            Enabled = Enabled,
            InputSource = InputSource,
            ParameterValues = values
        };
    }

    private void RebuildParameters(IReadOnlyDictionary<string, object>? preserveValues)
    {
        foreach (var old in Parameters)
        {
            old.ValueChanged -= OnParamValueChanged;
        }
        Parameters.Clear();

        foreach (var def in _definition.Metadata.Params)
        {
            object? initial = null;
            if (preserveValues is not null && preserveValues.TryGetValue(def.Name, out var prev))
            {
                // Keep user value only when type still matches cleanly.
                if (IsCompatibleValue(def.Type, prev))
                {
                    initial = prev;
                }
            }

            var vm = new FeatureParamViewModel(def, initial);
            vm.ValueChanged += OnParamValueChanged;
            Parameters.Add(vm);
        }

        OnPropertyChanged(nameof(HasParameters));
    }

    private static bool IsCompatibleValue(FeatureParamType type, object val) => type switch
    {
        FeatureParamType.Float => val is double or float,
        FeatureParamType.Int => val is int,
        FeatureParamType.Bool => val is bool,
        FeatureParamType.Vec2 => val is float[] a && a.Length >= 2,
        FeatureParamType.Color or FeatureParamType.Vec3 => val is float[] a && a.Length >= 3,
        _ => false
    };

    private void OnParamValueChanged(object? sender, EventArgs e)
    {
        StateChanged?.Invoke(this, EventArgs.Empty);
    }
}
