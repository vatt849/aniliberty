using Microsoft.UI.Xaml.Data;
using System;

namespace aniliberty.Helpers.Xaml;

public partial class FavCountConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, string language)
    {
        if (value is not int intVal)
        {
            return "0";
        }

        return intVal < 1000 ? intVal.ToString() : $"{(decimal)intVal / 1000:F2} K";
    }

    public object ConvertBack(object value, Type targetType, object parameter, string language) => throw new NotImplementedException();
}
