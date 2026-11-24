using System.Reflection;
using System.Runtime.CompilerServices;

namespace SmartPS.UiTests.Support;

/// <summary>Dịch vụ giả tự sinh cho interface: mọi phương thức trả về giá trị mặc định (Task hoàn tất, danh sách rỗng).</summary>
internal static class Stub
{
    public static T Of<T>() where T : class => DispatchProxy.Create<T, Proxy>();

    public static T Uninitialized<T>() where T : class => (T)RuntimeHelpers.GetUninitializedObject(typeof(T));

    public class Proxy : DispatchProxy
    {
        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
        {
            var type = targetMethod!.ReturnType;
            if (type == typeof(void)) return null;
            if (type == typeof(Task)) return Task.CompletedTask;
            if (type == typeof(ValueTask)) return default(ValueTask);
            if (type.IsGenericType && type.GetGenericTypeDefinition() == typeof(Task<>))
            {
                var inner = type.GetGenericArguments()[0];
                return typeof(Task).GetMethod(nameof(Task.FromResult))!.MakeGenericMethod(inner).Invoke(null, [DefaultFor(inner)]);
            }

            return DefaultFor(type);
        }

        private static object? DefaultFor(Type type)
        {
            if (type == typeof(string)) return string.Empty;
            if (type.IsValueType) return Activator.CreateInstance(type);
            if (type.IsArray) return Array.CreateInstance(type.GetElementType()!, 0);
            if (type.IsGenericType)
            {
                var def = type.GetGenericTypeDefinition();
                var arg = type.GetGenericArguments()[0];
                if (def == typeof(IReadOnlyList<>) || def == typeof(IEnumerable<>) || def == typeof(IReadOnlyCollection<>))
                    return Array.CreateInstance(arg, 0);
                if (def == typeof(List<>) || def == typeof(IList<>))
                    return Activator.CreateInstance(typeof(List<>).MakeGenericType(arg));
            }

            return null;
        }
    }
}
