using System.Globalization;
using System.Windows.Media;
using ColorGrade.App.Services;
using ColorGrade.Core.Models;

namespace ColorGrade.App.ViewModels;

public sealed class FeatureParamViewModel : ObservableObject
{
    private double _floatValue;
    private int _intValue;
    private bool _boolValue;
    private double _vecX;
    private double _vecY;
    private double _vecZ;

    public FeatureParameterDef Definition { get; }
    public string Name => Definition.Name;
    public string Label => Definition.Label;
    public string Unit => Definition.Unit;
    public bool HasUnit => !string.IsNullOrEmpty(Unit);
    public FeatureParamType Type => Definition.Type;
    public double Min => Definition.Min;
    public double Max => Definition.Max;
    public double Step => Definition.Step;

    public bool IsFloat => Type == FeatureParamType.Float;
    public bool IsInt => Type == FeatureParamType.Int;
    public bool IsBool => Type == FeatureParamType.Bool;
    public bool IsColor => Type == FeatureParamType.Color;
    public bool IsVec2 => Type == FeatureParamType.Vec2;
    public bool IsVec3 => Type == FeatureParamType.Vec3;

    public double FloatValue
    {
        get => _floatValue;
        set
        {
            var clamped = Math.Clamp(value, Min, Max);
            if (SetProperty(ref _floatValue, clamped))
            {
                OnPropertyChanged(nameof(FloatText));
                OnPropertyChanged(nameof(FormattedValue));
                RaiseValueChanged();
            }
            else
            {
                OnPropertyChanged(nameof(FloatText));
            }
        }
    }

    public string FloatText
    {
        get => FormatFloat(_floatValue);
        set
        {
            if (TryParseDouble(value, out var parsed))
            {
                FloatValue = parsed;
            }
            else
            {
                OnPropertyChanged(nameof(FloatText));
            }
        }
    }

    public int IntValue
    {
        get => _intValue;
        set
        {
            var clamped = (int)Math.Clamp(value, Min, Max);
            if (SetProperty(ref _intValue, clamped))
            {
                OnPropertyChanged(nameof(IntText));
                OnPropertyChanged(nameof(FormattedValue));
                RaiseValueChanged();
            }
            else
            {
                OnPropertyChanged(nameof(IntText));
            }
        }
    }

    public string IntText
    {
        get => _intValue.ToString(CultureInfo.InvariantCulture);
        set
        {
            if (int.TryParse(value?.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsedInt))
            {
                IntValue = parsedInt;
            }
            else if (TryParseDouble(value, out var parsedDouble))
            {
                IntValue = (int)Math.Round(parsedDouble);
            }
            else
            {
                OnPropertyChanged(nameof(IntText));
            }
        }
    }

    public bool BoolValue
    {
        get => _boolValue;
        set
        {
            if (SetProperty(ref _boolValue, value))
            {
                RaiseValueChanged();
            }
        }
    }

    public double VecX
    {
        get => _vecX;
        set
        {
            var clamped = IsColor ? Math.Clamp(value, 0.0, 1.0) : Math.Clamp(value, Min, Max);
            if (SetProperty(ref _vecX, clamped))
            {
                OnPropertyChanged(nameof(VecXText));
                OnPropertyChanged(nameof(ColorPreviewBrush));
                OnPropertyChanged(nameof(ColorHexText));
                RaiseValueChanged();
            }
            else
            {
                OnPropertyChanged(nameof(VecXText));
            }
        }
    }

    public string VecXText
    {
        get => FormatFloat(_vecX);
        set
        {
            if (TryParseDouble(value, out var parsed))
            {
                VecX = parsed;
            }
            else
            {
                OnPropertyChanged(nameof(VecXText));
            }
        }
    }

    public double VecY
    {
        get => _vecY;
        set
        {
            var clamped = IsColor ? Math.Clamp(value, 0.0, 1.0) : Math.Clamp(value, Min, Max);
            if (SetProperty(ref _vecY, clamped))
            {
                OnPropertyChanged(nameof(VecYText));
                OnPropertyChanged(nameof(ColorPreviewBrush));
                OnPropertyChanged(nameof(ColorHexText));
                RaiseValueChanged();
            }
            else
            {
                OnPropertyChanged(nameof(VecYText));
            }
        }
    }

    public string VecYText
    {
        get => FormatFloat(_vecY);
        set
        {
            if (TryParseDouble(value, out var parsed))
            {
                VecY = parsed;
            }
            else
            {
                OnPropertyChanged(nameof(VecYText));
            }
        }
    }

    public double VecZ
    {
        get => _vecZ;
        set
        {
            var clamped = IsColor ? Math.Clamp(value, 0.0, 1.0) : Math.Clamp(value, Min, Max);
            if (SetProperty(ref _vecZ, clamped))
            {
                OnPropertyChanged(nameof(VecZText));
                OnPropertyChanged(nameof(ColorPreviewBrush));
                OnPropertyChanged(nameof(ColorHexText));
                RaiseValueChanged();
            }
            else
            {
                OnPropertyChanged(nameof(VecZText));
            }
        }
    }

    public string VecZText
    {
        get => FormatFloat(_vecZ);
        set
        {
            if (TryParseDouble(value, out var parsed))
            {
                VecZ = parsed;
            }
            else
            {
                OnPropertyChanged(nameof(VecZText));
            }
        }
    }

    public Brush ColorPreviewBrush
    {
        get
        {
            byte r = ToByte(_vecX);
            byte g = ToByte(_vecY);
            byte b = ToByte(_vecZ);
            var brush = new SolidColorBrush(Color.FromRgb(r, g, b));
            brush.Freeze();
            return brush;
        }
    }

    public string ColorHexText
    {
        get => $"#{ToByte(_vecX):X2}{ToByte(_vecY):X2}{ToByte(_vecZ):X2}";
        set
        {
            if (ThemeManager.TryParseHexColor(value, out var col))
            {
                _vecX = col.R / 255.0;
                _vecY = col.G / 255.0;
                _vecZ = col.B / 255.0;
                OnPropertyChanged(nameof(VecX));
                OnPropertyChanged(nameof(VecY));
                OnPropertyChanged(nameof(VecZ));
                OnPropertyChanged(nameof(VecXText));
                OnPropertyChanged(nameof(VecYText));
                OnPropertyChanged(nameof(VecZText));
                OnPropertyChanged(nameof(ColorPreviewBrush));
                OnPropertyChanged(nameof(ColorHexText));
                RaiseValueChanged();
            }
            else
            {
                OnPropertyChanged(nameof(ColorHexText));
            }
        }
    }

    public string FormattedValue => Type switch
    {
        FeatureParamType.Float => string.IsNullOrEmpty(Unit)
            ? FormatFloat(_floatValue)
            : $"{_floatValue:+0.00;-0.00;0.00} {Unit}",
        FeatureParamType.Int => string.IsNullOrEmpty(Unit)
            ? _intValue.ToString(CultureInfo.InvariantCulture)
            : $"{_intValue} {Unit}",
        _ => string.Empty
    };

    public RelayCommand ResetCommand { get; }
    public event EventHandler? ValueChanged;

    public FeatureParamViewModel(FeatureParameterDef definition, object? initialValue = null)
    {
        Definition = definition;
        ResetCommand = new RelayCommand(ResetToDefault);
        ApplyRawValue(initialValue ?? definition.DefaultValue, notify: false);
    }

    public object GetBoxedValue() => Type switch
    {
        FeatureParamType.Float => _floatValue,
        FeatureParamType.Int => _intValue,
        FeatureParamType.Bool => _boolValue,
        FeatureParamType.Vec2 => new[] { (float)_vecX, (float)_vecY },
        FeatureParamType.Color or FeatureParamType.Vec3 => new[] { (float)_vecX, (float)_vecY, (float)_vecZ },
        _ => _floatValue
    };

    public void ResetToDefault()
    {
        ApplyRawValue(Definition.CloneDefaultValue(), notify: true);
    }

    private void ApplyRawValue(object value, bool notify)
    {
        switch (Type)
        {
            case FeatureParamType.Float:
                _floatValue = Convert.ToDouble(value, CultureInfo.InvariantCulture);
                OnPropertyChanged(nameof(FloatValue));
                OnPropertyChanged(nameof(FloatText));
                OnPropertyChanged(nameof(FormattedValue));
                break;
            case FeatureParamType.Int:
                _intValue = Convert.ToInt32(value, CultureInfo.InvariantCulture);
                OnPropertyChanged(nameof(IntValue));
                OnPropertyChanged(nameof(IntText));
                OnPropertyChanged(nameof(FormattedValue));
                break;
            case FeatureParamType.Bool:
                _boolValue = Convert.ToBoolean(value, CultureInfo.InvariantCulture);
                OnPropertyChanged(nameof(BoolValue));
                break;
            case FeatureParamType.Vec2:
                if (value is float[] v2 && v2.Length >= 2)
                {
                    _vecX = v2[0];
                    _vecY = v2[1];
                }
                OnPropertyChanged(nameof(VecX));
                OnPropertyChanged(nameof(VecY));
                OnPropertyChanged(nameof(VecXText));
                OnPropertyChanged(nameof(VecYText));
                break;
            case FeatureParamType.Color:
            case FeatureParamType.Vec3:
                if (value is float[] v3 && v3.Length >= 3)
                {
                    _vecX = v3[0];
                    _vecY = v3[1];
                    _vecZ = v3[2];
                }
                OnPropertyChanged(nameof(VecX));
                OnPropertyChanged(nameof(VecY));
                OnPropertyChanged(nameof(VecZ));
                OnPropertyChanged(nameof(VecXText));
                OnPropertyChanged(nameof(VecYText));
                OnPropertyChanged(nameof(VecZText));
                OnPropertyChanged(nameof(ColorPreviewBrush));
                OnPropertyChanged(nameof(ColorHexText));
                break;
        }

        if (notify)
        {
            RaiseValueChanged();
        }
    }

    private static string FormatFloat(double v) =>
        Math.Abs(v) < 1e-6 ? "0" : v.ToString("0.###", CultureInfo.InvariantCulture);

    private static bool TryParseDouble(string? text, out double value)
    {
        value = 0;
        if (string.IsNullOrWhiteSpace(text)) return false;

        var cleaned = text.Trim().Replace(',', '.');
        return double.TryParse(cleaned, NumberStyles.Float, CultureInfo.InvariantCulture, out value) &&
               double.IsFinite(value);
    }

    private static byte ToByte(double v) => (byte)Math.Clamp(Math.Round(v * 255.0), 0, 255);

    private void RaiseValueChanged() => ValueChanged?.Invoke(this, EventArgs.Empty);
}
