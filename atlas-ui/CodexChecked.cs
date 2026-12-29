using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Avalonia.Data.Converters;
using MacStorageAtlas.Core.Items;

namespace MacStorageAtlas.App.Converters;

public sealed class CodexChecked : IMultiValueConverter
{
    public static CodexChecked Instance { get; } = new();
    public object Convert(IList<object?> values, Type targetType, object? parameter, CultureInfo culture) =>
        values.Count == 2 && values[0] is DiskItem file && values[1] is DiskItem[] selected &&
        selected.Any(x => x.Path == file.Path);
}
