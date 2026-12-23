using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using Microsoft.Maui.Converters;

namespace PersonalHub.Client.common.converters
{
    /// <summary>
    /// 继承IValueConverter
    /// 自定义转换器
    /// 具体内容之后再写写
    /// </summary>
    public class commonConvert : IValueConverter
    {
        public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
        {
            return value;
            //row new NotImplementedException();
        }

        public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        {
            throw new NotImplementedException();
        }
    }

    public class IsEqualIntConverter : IValueConverter
    {
        public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
        {
            if (!int.TryParse(parameter?.ToString(), out int targetVal))
                return false;

            if(!int.TryParse(value?.ToString(),out int val))
                return false;
            return  val == targetVal;
        }

        public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        {
            if (value == null) 
                return false;

            return value.ToString();
        }
    }

}
