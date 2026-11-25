using System.Globalization;
using System.Text.RegularExpressions;

namespace Local8.Silksong.Core;

internal static class EquipmentText
{
	private static readonly Regex Breaks = new Regex("<(br\\s*/?|/p|page)\\s*>", RegexOptions.IgnoreCase);

	private static readonly Regex Tags = new Regex("<[^>]+>");

	internal static string Plain(string? text)
	{
		if (string.IsNullOrEmpty(text))
		{
			return "";
		}
		return Tags.Replace(Breaks.Replace(text, "\n"), "").Replace("\r", "").Replace("&nbsp;", " ")
			.Replace("&lt;", "<")
			.Replace("&gt;", ">")
			.Replace("&quot;", "\"")
			.Replace("&amp;", "&")
			.Trim();
	}

	internal static bool Matches(string name, string query)
	{
		if (string.IsNullOrWhiteSpace(query))
		{
			return true;
		}
		return CultureInfo.InvariantCulture.CompareInfo.IndexOf(name, query.Trim(), CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace) >= 0;
	}
}
