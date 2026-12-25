using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using Microsoft.Maui.Converters;
using Microsoft.Maui.Controls;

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
            // 选中时(value=true)把对应参数 1/2/3 写回 radioTest；取消选中不写回，避免互相覆盖
            if (value is bool b && b && int.TryParse(parameter?.ToString(), out int v))
                return v;
            return Binding.DoNothing;
        }
    }

    public sealed class IsMultiValueEqualConverter : IMultiValueConverter
    {
        public object? Convert(object[]? values, Type targetType, object? parameter, CultureInfo culture)
            => values is { Length: 2 } && Equals(values[0], values[1]);

        public object[]? ConvertBack(object? value, Type[] targetTypes, object? parameter, CultureInfo culture)
            => throw new NotImplementedException();
    }

}
