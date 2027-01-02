using System;
using System.Reflection;
using HarmonyLib;

namespace StorageMechanism
{
    // Compiled IL delegate helpers backed by HarmonyLib.MethodInvoker.
    // Compiles dynamic delegates once at startup to eliminate MethodInfo.Invoke / PropertyInfo.GetValue
    // array & reflection lookup overhead on hot WorkGiver / Tick paths.
    internal static class SMFastReflect
    {
        internal static Func<object, T> CompilePropertyGetter<T>(PropertyInfo prop)
        {
            MethodInfo getter = prop?.GetGetMethod(true);
            if (getter == null) return null;
            try
            {
                FastInvokeHandler handler = HarmonyLib.MethodInvoker.GetHandler(getter);
                if (handler != null)
                {
                    return instance =>
                    {
                        if (instance == null) return default;
                        object val = handler(instance);
                        return val is T typed ? typed : default;
                    };
                }
            }
            catch { }
            return instance =>
            {
                if (instance == null) return default;
                object val = prop.GetValue(instance, null);
                return val is T typed ? typed : default;
            };
        }

        internal static Func<object, T> CompileFieldGetter<T>(FieldInfo field)
        {
            if (field == null) return null;
            if (field.IsStatic)
            {
                if (field.FieldType == typeof(T))
                {
                    try
                    {
                        AccessTools.FieldRef<T> sref = AccessTools.StaticFieldRefAccess<T>(field);
                        if (sref != null) return _ => sref();
                    }
                    catch { }
                }
                return _ =>
                {
                    object val = field.GetValue(null);
                    return val is T typed ? typed : default;
                };
            }
            if (field.FieldType == typeof(T))
            {
                try
                {
                    AccessTools.FieldRef<object, T> fref = AccessTools.FieldRefAccess<object, T>(field);
                    if (fref != null) return instance => instance != null ? fref(instance) : default;
                }
                catch { }
            }
            return instance =>
            {
                if (instance == null) return default;
                object val = field.GetValue(instance);
                return val is T typed ? typed : default;
            };
        }

        internal static FastInvokeHandler CompileMethod(MethodInfo method)
        {
            if (method == null) return null;
            try
            {
                FastInvokeHandler handler = HarmonyLib.MethodInvoker.GetHandler(method);
                if (handler != null) return handler;
            }
            catch { }
            return (target, args) => method.Invoke(target, args);
        }
    }
}
