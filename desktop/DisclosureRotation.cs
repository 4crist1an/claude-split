using System.Globalization;
using Avalonia.Data.Converters;
using Avalonia.Media.Transformation;

namespace ClaudeSplit;

public sealed class DisclosureRotation : IValueConverter
{
    private static readonly TransformOperations Closed = TransformOperations.Parse("rotate(0deg)");
    private static readonly TransformOperations Open = TransformOperations.Parse("rotate(90deg)");

    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is true ? Open : Closed;

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}
