using System.Collections.Generic;
using System.Collections.Specialized;
using System.Text.RegularExpressions;
using System.Web;

namespace OpenDreamShared.Dream;

public static class ParamsHelpers {
    // A setting's name and its value. Anything between that and the next setting is ignored.
    private static readonly Regex QuotedValue = new("""((?:^|[;&?:])[^=;&"']*=\s*)(["'])((?:(?!\2)[^\\]|\\.)*)\2[^;&?:]*""", RegexOptions.Singleline);
    private static readonly Regex UnquotedValue = new("""((?:^|[;&?:])[^=;&"']*=)((?:\[\[[^\]]*\]\]|[^"';&?:\s])(?:\[\[[^\]]*\]\]|[^;&?:\s])*)[^;&?:]*""", RegexOptions.Singleline);
    private static readonly Regex EscapeCode = new(@"\\(.)", RegexOptions.Singleline);

    /// <summary>
    /// A winset() takes a value in quotes as it's written, apart from escape codes. This URL-encodes those values,
    /// so that <see cref="EnumerateParams2List"/> gives what was in the quotes.
    /// </summary>
    /// <param name="winsetParams">The parameters of the winset()</param>
    /// <param name="forParser">Whether the DMF parser reads the values next. That needs quotes around all of them, as
    /// it would take a decoded space or semicolon for the end of the value.</param>
    public static string EncodeQuotedValues(string winsetParams, bool forParser) {
        if (forParser)
            winsetParams = UnquotedValue.Replace(winsetParams, match => match.Groups[1].Value + QuoteValue(HttpUtility.UrlDecode(match.Groups[2].Value)));

        return QuotedValue.Replace(winsetParams, match => {
            string value = EscapeCode.Replace(match.Groups[3].Value, code => code.Groups[1].Value switch {
                "n" => "\n",
                "t" => "\t",
                var character => character
            });

            return match.Groups[1].Value + HttpUtility.UrlEncode(forParser ? QuoteValue(value) : value);
        });
    }

    /// <summary>
    /// Puts a value in quotes, so that a winset() takes it as it is
    /// </summary>
    public static string QuoteValue(string value) {
        return '"' + value.Replace("\\", "\\\\").Replace("\"", "\\\"") + '"';
    }

    /// <summary>
    /// Enumerates every key and value in a list2params string
    /// </summary>
    /// <returns>Each key in the list, and a <see cref="string"/> for a single value or <see cref="IEnumerable{string}"/> for multiple values</returns>
    public static IEnumerable<KeyValuePair<string, object>> EnumerateParams2List(string queryString) {
        queryString = queryString.Replace(";", "&");
        NameValueCollection query = HttpUtility.ParseQueryString(queryString);

        foreach (string? queryKey in query.AllKeys) {
            string[]? queryValues = query.GetValues(queryKey);

            if (queryValues == null)
                continue;

            if (queryKey == null) { // queryValues contains every value without a key
                foreach (string value in queryValues.Distinct()) {
                    int count = queryValues.Count(item => item == value);

                    if (count > 1) { // "a;a;a" creates list(a=list("","",""))
                        yield return new(value, Enumerable.Repeat(string.Empty, count));
                    } else {
                        yield return new(value, string.Empty);
                    }
                }
            } else {
                yield return new(queryKey, queryValues.Length > 1 ? queryValues : queryValues[0]);
            }
        }
    }
}
