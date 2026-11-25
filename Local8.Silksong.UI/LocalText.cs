using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using TeamCherry.Localization;
using UnityEngine;

namespace Local8.Silksong.UI;

internal static class LocalText
{
	private static readonly Dictionary<string, string[]> Rows;

	private static readonly List<KeyValuePair<string, string[]>> Fragments;

	private static readonly Dictionary<string, int> Columns;

	private static readonly Dictionary<string, string> KeyLabels;

	private static readonly string[] Cultures;

	private static LanguageCode lastLanguage;

	private static int column;

	internal static IEnumerable<string> Keys => Rows.Keys;

	private static int CurrentColumn
	{
		get
		{
			LanguageCode languageCode = Language.CurrentLanguage();
			if (languageCode != lastLanguage)
			{
				lastLanguage = languageCode;
				column = Resolve(languageCode.ToString());
			}
			return column;
		}
	}

	internal static string FontSample => CurrentColumn switch
	{
		5 => "遊設定あア", 
		6 => "한글설정", 
		8 => "Играёж", 
		9 => "设置远线", 
		10 => "設定遠線", 
		_ => "ñéÅß", 
	};

	static LocalText()
	{
		Rows = new Dictionary<string, string[]>(StringComparer.Ordinal);
		Fragments = new List<KeyValuePair<string, string[]>>();
		Columns = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
		KeyLabels = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
		{
			["LeftAlt"] = "Alt izq.",
			["Left Alt"] = "Alt izq.",
			["RightAlt"] = "Alt der.",
			["Right Alt"] = "Alt der.",
			["UpArrow"] = "Flecha arriba",
			["Up Arrow"] = "Flecha arriba",
			["DownArrow"] = "Flecha abajo",
			["Down Arrow"] = "Flecha abajo",
			["LeftArrow"] = "Flecha izquierda",
			["Left Arrow"] = "Flecha izquierda",
			["RightArrow"] = "Flecha derecha",
			["Right Arrow"] = "Flecha derecha",
			["Backspace"] = "Retroceso",
			["Return"] = "Intro",
			["Enter"] = "Intro",
			["Delete"] = "Supr.",
			["PageUp"] = "Repág.",
			["Page Up"] = "Repág.",
			["PageDown"] = "Avpág.",
			["Page Down"] = "Avpág.",
			["Home"] = "Inicio",
			["End"] = "Fin",
			["Insert"] = "Ins.",
			["CapsLock"] = "Bloq. mayús.",
			["Caps Lock"] = "Bloq. mayús.",
			["Space"] = "Espacio",
			["Left Shift"] = "Mayús izq.",
			["Right Shift"] = "Mayús der.",
			["Left Ctrl"] = "Ctrl izq.",
			["Right Ctrl"] = "Ctrl der.",
			["NumPadEnter"] = "Intro num.",
			["Numpad Enter"] = "Intro num.",
			["Numpad Period"] = "Num ."
		};
		Cultures = new string[11]
		{
			"es-ES", "en-US", "fr-FR", "it-IT", "de-DE", "ja-JP", "ko-KR", "pt-BR", "ru-RU", "zh-CN",
			"zh-TW"
		};
		lastLanguage = (LanguageCode)(-1);
		column = 1;
		using Stream stream = typeof(LocalText).Assembly.GetManifestResourceStream("SilksongLocal8.Localization.tsv") ?? throw new InvalidDataException("Embedded menu localization was missing.");
		using StreamReader streamReader = new StreamReader(stream);
		string[] array = streamReader.ReadLine().Split('\t');
		for (int i = 0; i < array.Length; i++)
		{
			Columns.Add(array[i], i);
		}
		string text;
		while ((text = streamReader.ReadLine()) != null)
		{
			string[] array2 = text.Split('\t');
			Rows.Add(array2[0], array2);
			string text2 = array2[0];
			if (text2.Length > 5 && (char.IsWhiteSpace(text2[0]) || char.IsWhiteSpace(text2[text2.Length - 1])))
			{
				Fragments.Add(new KeyValuePair<string, string[]>(text2, array2));
			}
		}
		Fragments.Sort((KeyValuePair<string, string[]> a, KeyValuePair<string, string[]> b) => b.Key.Length.CompareTo(a.Key.Length));
	}

	internal static bool HasKey(string key)
	{
		return Rows.ContainsKey(key);
	}

	private static int Resolve(string language)
	{
		string text = language.Replace('-', '_');
		if (Columns.TryGetValue(text, out var value))
		{
			return value;
		}
		if (text.Equals("ZH_Hant", StringComparison.OrdinalIgnoreCase) || text.Equals("ZH_HK", StringComparison.OrdinalIgnoreCase) || text.Equals("ZH_MO", StringComparison.OrdinalIgnoreCase))
		{
			return Columns["ZH_TW"];
		}
		int num = text.IndexOf('_');
		if (num < 0 || !Columns.TryGetValue(text.Substring(0, num), out var value2))
		{
			return Columns["EN"];
		}
		return value2;
	}

	internal static string T(string text)
	{
		return Translate(text, CurrentColumn);
	}

	internal static string Translate(string text, string language)
	{
		return Translate(text, Resolve(language));
	}

	internal static string Binding(string label)
	{
		return Binding(label, CurrentColumn);
	}

	internal static string Binding(string label, string language)
	{
		return Binding(label, Resolve(language));
	}

	private static string Binding(string label, int index)
	{
		if (string.IsNullOrEmpty(label))
		{
			return label;
		}
		string key = (KeyLabels.TryGetValue(label, out string value) ? value : label);
		if (Rows.TryGetValue(key, out string[] value2))
		{
			return value2[index];
		}
		if (label.StartsWith("Num ", StringComparison.Ordinal) && label.Length == 5 && char.IsDigit(label[4]))
		{
			return Format("Num {0}", index, new object[1] { label[4] });
		}
		if (!label.Contains(" + "))
		{
			return label;
		}
		string[] array = label.Split(new string[1] { " + " }, StringSplitOptions.None);
		for (int i = 0; i < array.Length; i++)
		{
			array[i] = Binding(array[i], index);
		}
		return string.Join(" + ", array);
	}

	internal static string UserError(string message, string fallback = "Error del mod. Consulta el informe para ver los detalles.")
	{
		if (HasKey(message))
		{
			return message;
		}
		foreach (KeyValuePair<string, string[]> fragment in Fragments)
		{
			if (message.StartsWith(fragment.Key, StringComparison.Ordinal) || message.EndsWith(fragment.Key, StringComparison.Ordinal))
			{
				return message;
			}
		}
		return fallback;
	}

	internal static string EquipmentSubtitle(string source)
	{
		return EquipmentSubtitle(source, CurrentColumn);
	}

	internal static string EquipmentSubtitle(string source, string language)
	{
		return EquipmentSubtitle(source, Resolve(language));
	}

	private static string EquipmentSubtitle(string source, int index)
	{
		if (index == 0)
		{
			return source;
		}
		string[] array = source.Split(new string[1] { " · " }, StringSplitOptions.None);
		for (int i = 0; i < array.Length; i++)
		{
			array[i] = ((array[i].StartsWith("Ranura ", StringComparison.Ordinal) && int.TryParse(array[i].Substring("Ranura ".Length), out var result)) ? Format("Ranura {0}", index, new object[1] { result }) : Translate(array[i], index));
		}
		return string.Join(" · ", array);
	}

	private static string Translate(string text, int index)
	{
		if (index == 0 || string.IsNullOrEmpty(text))
		{
			return text;
		}
		if (Rows.TryGetValue(text, out string[] value))
		{
			return value[index];
		}
		KeyValuePair<string, string[]>? keyValuePair = null;
		KeyValuePair<string, string[]>? keyValuePair2 = null;
		foreach (KeyValuePair<string, string[]> fragment in Fragments)
		{
			if (!keyValuePair.HasValue && text.StartsWith(fragment.Key, StringComparison.Ordinal))
			{
				keyValuePair = fragment;
			}
			if (!keyValuePair2.HasValue && text.EndsWith(fragment.Key, StringComparison.Ordinal))
			{
				keyValuePair2 = fragment;
			}
			if (keyValuePair.HasValue && keyValuePair2.HasValue)
			{
				break;
			}
		}
		int num = keyValuePair?.Key.Length ?? 0;
		int num2 = text.Length - (keyValuePair2?.Key.Length ?? 0);
		if (num > num2 || (!keyValuePair.HasValue && !keyValuePair2.HasValue))
		{
			return text;
		}
		return (keyValuePair.HasValue ? keyValuePair.GetValueOrDefault().Value[index] : null) + text.Substring(num, num2 - num) + (keyValuePair2.HasValue ? keyValuePair2.GetValueOrDefault().Value[index] : null);
	}

	internal static string Format(string template, string language, params object[] values)
	{
		return Format(template, Resolve(language), values);
	}

	private static string Format(string template, int index, object[] values)
	{
		return string.Format(CultureInfo.GetCultureInfo(Cultures[index]), Translate(template, index), values);
	}

	internal static string F(string template, params object[] values)
	{
		return Format(template, CurrentColumn, values);
	}

	internal static void Label(Rect r, string text, GUIStyle style)
	{
		GUI.Label(r, T(text), style);
	}

	internal static void Label(Rect r, GUIContent text, GUIStyle style)
	{
		GUI.Label(r, new GUIContent(T(text.text), text.image, T(text.tooltip)), style);
	}

	internal static void LayoutLabel(string text, params GUILayoutOption[] options)
	{
		GUILayout.Label(T(text), options);
	}

	internal static void LayoutLabel(string text, GUIStyle style, params GUILayoutOption[] options)
	{
		GUILayout.Label(T(text), style, options);
	}

	internal static void LayoutLabel(GUIContent text, GUIStyle style, params GUILayoutOption[] options)
	{
		GUILayout.Label(new GUIContent(T(text.text), text.image, T(text.tooltip)), style, options);
	}
}
