using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using Local8.Silksong.Core;
using Newtonsoft.Json;
using UnityEngine;

namespace Local8.Silksong.Diagnostics;

internal sealed class FieldReader
{
	private const BindingFlags Flags = BindingFlags.DeclaredOnly | BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;

	private readonly Dictionary<Type, FieldInfo[]> fields = new Dictionary<Type, FieldInfo[]>();

	private readonly HashSet<object> visited = new HashSet<object>(ReferenceComparer<object>.Instance);

	private readonly Transform primary;

	private int remainingValues = 2048;

	internal int TruncatedValues { get; private set; }

	internal int FailedReads { get; private set; }

	internal int BudgetLimitedRecords { get; private set; }

	internal int GraphReferences { get; private set; }

	internal FieldReader(Transform primary)
	{
		this.primary = primary;
	}

	internal void BeginRecord(int maxValues = 2048)
	{
		remainingValues = Math.Max(1, maxValues);
		visited.Clear();
	}

	private void LimitedRecord()
	{
		TruncatedValues++;
		BudgetLimitedRecords++;
	}

	internal FieldInfo? Find(Type type, string name)
	{
		Type type2 = type;
		while (type2 != null)
		{
			FieldInfo[] array = Fields(type2);
			foreach (FieldInfo fieldInfo in array)
			{
				if (fieldInfo.Name == name)
				{
					return fieldInfo;
				}
			}
			type2 = type2.BaseType;
		}
		return null;
	}

	internal object? Read(object? instance, Type type, string name)
	{
		return Find(type, name)?.GetValue(instance);
	}

	private FieldInfo[] Fields(Type type)
	{
		if (!fields.TryGetValue(type, out FieldInfo[] value))
		{
			fields.Add(type, value = type.GetFields(BindingFlags.DeclaredOnly | BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic));
		}
		return value;
	}

	internal void WriteFields(JsonWriter w, object? instance, Type type, bool includeStatic, int maxDepth = 2, int maxValues = 2048)
	{
		BeginRecord(maxValues);
		w.WriteStartObject();
		Type type2 = type;
		while (type2 != null && type2 != typeof(MonoBehaviour) && type2 != typeof(ScriptableObject) && type2 != typeof(UnityEngine.Object))
		{
			FieldInfo[] array = Fields(type2);
			foreach (FieldInfo fieldInfo in array)
			{
				if (fieldInfo.IsStatic == includeStatic && (includeStatic || instance != null))
				{
					if (remainingValues <= 0)
					{
						w.WritePropertyName("$recordValueLimit");
						w.WriteValue(value: true);
						LimitedRecord();
						w.WriteEndObject();
						return;
					}
					object value;
					try
					{
						value = fieldInfo.GetValue(instance);
					}
					catch (Exception ex)
					{
						FailedReads++;
						w.WritePropertyName(type2.FullName + "." + fieldInfo.Name);
						w.WriteValue("<unreadable:" + ex.GetType().Name + ">");
						continue;
					}
					w.WritePropertyName(type2.FullName + "." + fieldInfo.Name);
					WriteValue(w, value, maxDepth);
				}
			}
			type2 = type2.BaseType;
		}
		w.WriteEndObject();
	}

	internal void WriteValue(JsonWriter w, object? value, int depth)
	{
		if (remainingValues-- <= 0)
		{
			w.WriteStartObject();
			Property(w, "recordValueLimit", true);
			w.WriteEndObject();
			LimitedRecord();
			return;
		}
		if (value == null)
		{
			w.WriteNull();
			return;
		}
		string text = value as string;
		if (text != null)
		{
			if (text.Length > 2048)
			{
				text = text.Substring(0, 2048) + "<truncated>";
				TruncatedValues++;
			}
			w.WriteValue(text);
			return;
		}
		Type type = value.GetType();
		if (value is IntPtr || value is UIntPtr)
		{
			w.WriteValue("<native pointer>");
			return;
		}
		if (value is Type type2)
		{
			w.WriteValue(type2.FullName);
			return;
		}
		if (value is MemberInfo memberInfo)
		{
			w.WriteValue(memberInfo.DeclaringType?.FullName + "." + memberInfo.Name);
			return;
		}
		if (type.IsEnum)
		{
			w.WriteValue(value.ToString());
			return;
		}
		if (type.IsPrimitive || value is decimal)
		{
			w.WriteValue(value);
			return;
		}
		if (value is UnityEngine.Object value2)
		{
			WriteObject(w, value2);
			return;
		}
		if (value is Delegate callback)
		{
			WriteDelegate(w, callback);
			return;
		}
		if (value is byte[] array)
		{
			w.WriteStartObject();
			Property(w, "type", "byte[]");
			Property(w, "length", array.Length);
			w.WriteEndObject();
			return;
		}
		if (IsGraphReference(type))
		{
			w.WriteStartObject();
			Property(w, "type", type.FullName);
			Property(w, "graphReference", true);
			if (Read(value, type, "name") is string text2)
			{
				Property(w, "name", (text2.Length <= 2048) ? text2 : text2.Substring(0, 2048));
			}
			w.WriteEndObject();
			GraphReferences++;
			return;
		}
		if (depth < 0)
		{
			w.WriteStartObject();
			Property(w, "type", type.FullName);
			Property(w, "depthLimit", true);
			w.WriteEndObject();
			TruncatedValues++;
			return;
		}
		if (!type.IsValueType && !visited.Add(value))
		{
			w.WriteStartObject();
			Property(w, "type", type.FullName);
			Property(w, "referenceSeen", true);
			w.WriteEndObject();
			return;
		}
		bool flag = type.Assembly == typeof(List<>).Assembly || type.IsArray;
		if (flag && value is IList list)
		{
			w.WriteStartObject();
			Property(w, "type", type.FullName);
			Property(w, "count", list.Count);
			w.WritePropertyName("items");
			w.WriteStartArray();
			int i;
			for (i = 0; i < Math.Min(list.Count, 256); i++)
			{
				if (remainingValues <= 0)
				{
					break;
				}
				WriteValue(w, list[i], depth - 1);
			}
			w.WriteEndArray();
			if (i < list.Count)
			{
				Property(w, "truncated", true);
				TruncatedValues++;
				if (remainingValues <= 0)
				{
					BudgetLimitedRecords++;
				}
			}
			w.WriteEndObject();
			return;
		}
		if (flag && value is IDictionary dictionary)
		{
			w.WriteStartObject();
			Property(w, "type", type.FullName);
			Property(w, "count", dictionary.Count);
			w.WritePropertyName("entries");
			w.WriteStartArray();
			int num = 0;
			foreach (DictionaryEntry item in dictionary)
			{
				if (num == 256 || remainingValues < 2)
				{
					break;
				}
				w.WriteStartObject();
				w.WritePropertyName("key");
				WriteValue(w, item.Key, depth - 1);
				w.WritePropertyName("value");
				WriteValue(w, item.Value, depth - 1);
				w.WriteEndObject();
				num++;
			}
			w.WriteEndArray();
			if (num < dictionary.Count)
			{
				Property(w, "truncated", true);
				TruncatedValues++;
				if (remainingValues < 2)
				{
					BudgetLimitedRecords++;
				}
			}
			w.WriteEndObject();
			return;
		}
		w.WriteStartObject();
		Property(w, "type", type.FullName);
		w.WritePropertyName("fields");
		w.WriteStartObject();
		int num2 = 0;
		bool flag2 = false;
		Type type3 = type;
		while (type3 != null && type3 != typeof(object))
		{
			FieldInfo[] array2 = Fields(type3);
			foreach (FieldInfo fieldInfo in array2)
			{
				if (!fieldInfo.IsStatic)
				{
					if (++num2 > 80 || remainingValues <= 0)
					{
						TruncatedValues++;
						flag2 = true;
						break;
					}
					object value3;
					try
					{
						value3 = fieldInfo.GetValue(value);
					}
					catch (Exception ex)
					{
						value3 = "<unreadable:" + ex.GetType().Name + ">";
						FailedReads++;
					}
					w.WritePropertyName(type3.Name + "." + fieldInfo.Name);
					WriteValue(w, value3, depth - 1);
				}
			}
			if (flag2)
			{
				break;
			}
			type3 = type3.BaseType;
		}
		w.WriteEndObject();
		if (flag2)
		{
			Property(w, "fieldsTruncated", true);
			if (remainingValues <= 0)
			{
				BudgetLimitedRecords++;
			}
		}
		w.WriteEndObject();
	}

	private static bool IsGraphReference(Type type)
	{
		Type type2 = type;
		while (type2 != null)
		{
			bool flag;
			switch (type2.FullName)
			{
			case "HutongGames.PlayMaker.Fsm":
			case "HutongGames.PlayMaker.FsmState":
			case "HutongGames.PlayMaker.FsmStateAction":
				flag = true;
				break;
			default:
				flag = false;
				break;
			}
			if (flag)
			{
				return true;
			}
			type2 = type2.BaseType;
		}
		return false;
	}

	internal void WriteObject(JsonWriter w, UnityEngine.Object? value)
	{
		if ((object)value == null)
		{
			w.WriteNull();
			return;
		}
		if (!value)
		{
			w.WriteValue("<destroyed Unity object>");
			return;
		}
		w.WriteStartObject();
		Property(w, "type", value.GetType().FullName);
		Property(w, "name", value.name);
		Property(w, "instanceId", value.GetInstanceID());
		GameObject gameObject = value as GameObject;
		if (value is Component component)
		{
			gameObject = component.gameObject;
		}
		if ((bool)gameObject)
		{
			Property(w, "path", ObjectPath(gameObject.transform));
			Property(w, "scene", gameObject.scene.name);
			Property(w, "active", gameObject.activeInHierarchy);
			Property(w, "activeSelf", gameObject.activeSelf);
			Property(w, "layer", gameObject.layer);
			Property(w, "tag", gameObject.tag);
			Property(w, "primaryOwned", gameObject.transform == primary || gameObject.transform.IsChildOf(primary));
		}
		w.WriteEndObject();
	}

	private void WriteDelegate(JsonWriter w, Delegate callback)
	{
		w.WriteStartArray();
		int num = 0;
		Delegate[] invocationList = callback.GetInvocationList();
		foreach (Delegate obj in invocationList)
		{
			if (num++ >= 64 || remainingValues-- <= 0)
			{
				w.WriteStartObject();
				Property(w, "subscribersTruncated", true);
				w.WriteEndObject();
				LimitedRecord();
				break;
			}
			w.WriteStartObject();
			Property(w, "method", obj.Method.DeclaringType?.FullName + "." + obj.Method.Name);
			Property(w, "targetType", obj.Target?.GetType().FullName);
			if (obj.Target is UnityEngine.Object value)
			{
				w.WritePropertyName("target");
				WriteObject(w, value);
			}
			w.WriteEndObject();
		}
		w.WriteEndArray();
	}

	internal static string ObjectPath(Transform? value)
	{
		if (!value)
		{
			return "<missing>";
		}
		string text = value.name;
		int num = 0;
		while ((bool)value.parent && ++num < 64)
		{
			value = value.parent;
			text = value.name + "/" + text;
		}
		return text;
	}

	internal static void Property(JsonWriter writer, string name, object? value)
	{
		writer.WritePropertyName(name);
		writer.WriteValue(value);
	}
}
