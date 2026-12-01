using System;
using System.Globalization;
using System.Windows.Data;

namespace RobotNES;

/// <summary>
/// Fucking ridiculous that i need a converter for a fucking simple UI task like this. RobotUIFramework C# port is coming soon...   
/// </summary>
public class SlotConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        if (value is null || parameter is null)
            return Binding.DoNothing;
        
        return (int) value == int.Parse((string) parameter);
    }

    public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        if (value is null || parameter is null)
            return Binding.DoNothing;
        
        if (value is true)
            return int.Parse((string)parameter);

        return Binding.DoNothing;
    }
}