using System.Collections.Generic;
using System.Collections.Specialized;
using System.Text.RegularExpressions;
using System.Web;

namespace OpenDreamShared.Dream;

public static class ParamsHelpers {
    private static readonly Regex QuotedValue = new("=\\s*\"((?:[^\"\\\\]|\\\\.)*)\"", RegexOptions.Singleline);
    private static readonly Regex EscapeCode = new(@"\\(.)", RegexOptions.Singleline);

    /// <summary>
    /// A winset() takes a value in quotes as it's written, apart from escape codes. This URL-encodes those values,
    /// so that <see cref="EnumerateParams2List"/> gives what was in the quotes.
    /// </summary>
    public static string EncodeQuotedValues(string winsetParams) {
        return QuotedValue.Replace(winsetParams, match => {
            string value = EscapeCode.Replace(match.Groups[1].Value, code => code.Groups[1].Value switch {
                "n" => "\n",
                "t" => "\t",
                var character => character
            });

            return "=" + HttpUtility.UrlEncode(value);
        });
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
