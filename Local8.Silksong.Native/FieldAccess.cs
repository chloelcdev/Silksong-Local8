using System;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using System.Security;

namespace Local8.Silksong.Native;

internal static class FieldAccess
{
	internal sealed class InstanceField<T, F>
	{
		private readonly Func<T, F> read;

		private readonly Action<T, F> write;

		internal readonly bool Compiled;

		internal InstanceField(Func<T, F> read, Action<T, F> write, bool compiled)
		{
			this.read = read;
			this.write = write;
			Compiled = compiled;
		}

		internal F Get(T instance)
		{
			return read(instance);
		}

		internal void Set(T instance, F value)
		{
			write(instance, value);
		}
	}

	internal sealed class StaticField<F>
	{
		private readonly Func<F> read;

		private readonly Action<F> write;

		internal readonly bool Compiled;

		internal StaticField(Func<F> read, Action<F> write, bool compiled)
		{
			this.read = read;
			this.write = write;
			Compiled = compiled;
		}

		internal F Get()
		{
			return read();
		}

		internal void Set(F value)
		{
			write(value);
		}
	}

	internal static int CompiledCount { get; private set; }

	internal static int FallbackCount { get; private set; }

	internal static T StaticMethod<T>(Type owner, string name, params Type[] parameters) where T : Delegate
	{
		MethodInfo methodInfo = owner.GetMethod(name, BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic, null, parameters, null) ?? throw new MissingMethodException(owner.FullName, name);
		if (!methodInfo.IsStatic || methodInfo.IsAbstract || methodInfo.ContainsGenericParameters)
		{
			throw new InvalidOperationException("Changed native static method contract: " + methodInfo);
		}
		return (T)Delegate.CreateDelegate(typeof(T), methodInfo);
	}

	internal static T OpenMethod<T>(Type owner, string name, params Type[] parameters) where T : Delegate
	{
		MethodInfo methodInfo = owner.GetMethod(name, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic, null, parameters, null) ?? throw new MissingMethodException(owner.FullName, name);
		if (methodInfo.IsStatic || methodInfo.IsAbstract || methodInfo.ContainsGenericParameters)
		{
			throw new InvalidOperationException("Changed native method contract: " + methodInfo);
		}
		return (T)Delegate.CreateDelegate(typeof(T), methodInfo);
	}

	internal static FieldInfo Field(Type type, string name)
	{
		Type type2 = type;
		while (type2 != null)
		{
			FieldInfo field = type2.GetField(name, BindingFlags.DeclaredOnly | BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
			if (field != null)
			{
				return field;
			}
			type2 = type2.BaseType;
		}
		throw new MissingFieldException(type.FullName, name);
	}

	private static void Check<F>(FieldInfo f, bool isStatic)
	{
		if (f.IsStatic != isStatic || f.IsLiteral || (f.FieldType != typeof(F) && (!f.FieldType.IsEnum || !(Enum.GetUnderlyingType(f.FieldType) == typeof(F)))))
		{
			throw new InvalidOperationException("Changed field contract: " + f);
		}
	}

	private static bool IsVolatile(FieldInfo f)
	{
		return Array.IndexOf(f.GetRequiredCustomModifiers(), typeof(IsVolatile)) >= 0;
	}

	private static F ReadFallback<F>(FieldInfo f, object? instance)
	{
		object value = f.GetValue(instance);
		if (!f.FieldType.IsEnum || !(typeof(F) != f.FieldType))
		{
			return (F)value;
		}
		return (F)Convert.ChangeType(value, typeof(F));
	}

	private static object? WriteFallback<F>(FieldInfo f, F value)
	{
		if (!f.FieldType.IsEnum || !(typeof(F) != f.FieldType))
		{
			return value;
		}
		return Enum.ToObject(f.FieldType, value);
	}

	private static void WriteReflection<F>(FieldInfo f, object? instance, F value)
	{
		if (f.IsInitOnly)
		{
			throw new InvalidOperationException("Cannot write readonly field: " + f.Name);
		}
		f.SetValue(instance, WriteFallback(f, value));
	}

	internal static InstanceField<T, F> Instance<T, F>(string name)
	{
		FieldInfo f = Field(typeof(T), name);
		Check<F>(f, isStatic: false);
		if (typeof(T).IsValueType)
		{
			throw new NotSupportedException("Actor field owners must be reference types.");
		}
		try
		{
			DynamicMethod dynamicMethod = new DynamicMethod("Local8_get_" + name, typeof(F), new Type[1] { typeof(T) }, f.Module, skipVisibility: true);
			ILGenerator iLGenerator = dynamicMethod.GetILGenerator();
			iLGenerator.Emit(OpCodes.Ldarg_0);
			if (IsVolatile(f))
			{
				iLGenerator.Emit(OpCodes.Volatile);
			}
			iLGenerator.Emit(OpCodes.Ldfld, f);
			iLGenerator.Emit(OpCodes.Ret);
			DynamicMethod dynamicMethod2 = new DynamicMethod("Local8_set_" + name, typeof(void), new Type[2]
			{
				typeof(T),
				typeof(F)
			}, f.Module, skipVisibility: true);
			iLGenerator = dynamicMethod2.GetILGenerator();
			iLGenerator.Emit(OpCodes.Ldarg_0);
			iLGenerator.Emit(OpCodes.Ldarg_1);
			if (IsVolatile(f))
			{
				iLGenerator.Emit(OpCodes.Volatile);
			}
			iLGenerator.Emit(OpCodes.Stfld, f);
			iLGenerator.Emit(OpCodes.Ret);
			InstanceField<T, F> result = new InstanceField<T, F>((Func<T, F>)dynamicMethod.CreateDelegate(typeof(Func<T, F>)), f.IsInitOnly ? ((Action<T, F>)((T i, F v) =>
			{
				throw new InvalidOperationException("Cannot write readonly field: " + f.Name);
			})) : ((Action<T, F>)dynamicMethod2.CreateDelegate(typeof(Action<T, F>))), compiled: true);
			CompiledCount++;
			return result;
		}
		catch (Exception ex) when (ex is NotSupportedException || ex is MemberAccessException || ex is SecurityException)
		{
			FallbackCount++;
			return new InstanceField<T, F>((T i) => ReadFallback<F>(f, i), (T i, F v) =>
			{
				WriteReflection(f, i, v);
			}, compiled: false);
		}
	}

	internal static StaticField<F> Static<F>(Type type, string name)
	{
		FieldInfo f = Field(type, name);
		Check<F>(f, isStatic: true);
		try
		{
			DynamicMethod dynamicMethod = new DynamicMethod("Local8_get_" + name, typeof(F), Type.EmptyTypes, f.Module, skipVisibility: true);
			ILGenerator iLGenerator = dynamicMethod.GetILGenerator();
			if (IsVolatile(f))
			{
				iLGenerator.Emit(OpCodes.Volatile);
			}
			iLGenerator.Emit(OpCodes.Ldsfld, f);
			iLGenerator.Emit(OpCodes.Ret);
			DynamicMethod dynamicMethod2 = new DynamicMethod("Local8_set_" + name, typeof(void), new Type[1] { typeof(F) }, f.Module, skipVisibility: true);
			iLGenerator = dynamicMethod2.GetILGenerator();
			iLGenerator.Emit(OpCodes.Ldarg_0);
			if (IsVolatile(f))
			{
				iLGenerator.Emit(OpCodes.Volatile);
			}
			iLGenerator.Emit(OpCodes.Stsfld, f);
			iLGenerator.Emit(OpCodes.Ret);
			StaticField<F> result = new StaticField<F>((Func<F>)dynamicMethod.CreateDelegate(typeof(Func<F>)), f.IsInitOnly ? ((Action<F>)((F v) =>
			{
				throw new InvalidOperationException("Cannot write readonly field: " + f.Name);
			})) : ((Action<F>)dynamicMethod2.CreateDelegate(typeof(Action<F>))), compiled: true);
			CompiledCount++;
			return result;
		}
		catch (Exception ex) when (ex is NotSupportedException || ex is MemberAccessException || ex is SecurityException)
		{
			FallbackCount++;
			return new StaticField<F>(() => ReadFallback<F>(f, null), (F v) =>
			{
				WriteReflection(f, null, v);
			}, compiled: false);
		}
	}
}
