using System;
using System.Collections.Generic;
using System.Linq;

namespace Temenos.API.Helper
{
    public class MaskedNameResult
    {
        public string Firstname { get; set; } = string.Empty;
        public string Middlename { get; set; } = string.Empty;
        public string Lastname { get; set; } = string.Empty;
    }

    public class NameMasking
    {
        public static MaskedNameResult FormatMaskedName(
            string? firstName,
            string? middleName,
            string? lastName)
        {
            string firstname = string.Join(" ", MaskTokens(firstName));
            string middlename = string.Join(" ", MaskTokens(middleName));
            string lastname = string.IsNullOrWhiteSpace(lastName)
                ? string.Empty
                : $"{char.ToUpperInvariant(lastName.Trim()[0])}.";

            return new MaskedNameResult
            {
                Firstname = firstname,
                Middlename = middlename,
                Lastname = lastname
            };
        }

        private static IEnumerable<string> MaskTokens(string? input)
        {
            if (string.IsNullOrWhiteSpace(input))
            {
                return Enumerable.Empty<string>();
            }

            return input
                .Trim()
                .Split(' ', StringSplitOptions.RemoveEmptyEntries)
                .Select(MaskToken);
        }

        private static string MaskToken(string token)
        {
            string upper = token.ToUpperInvariant();
            if (upper.Length <= 2)
            {
                return upper;
            }

            return $"{upper[0]}{new string('*', upper.Length - 2)}{upper[^1]}";
        }
    }
}