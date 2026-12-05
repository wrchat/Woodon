using System;
using System.Collections.Generic;

namespace Karmo.EditorKit.Hierarchy
{
    // Orders names so that digit runs compare as numbers: "Seat 2" before "Seat 10".
    internal sealed class NaturalOrder : IComparer<string>
    {
        public static readonly NaturalOrder Instance = new NaturalOrder();

        public int Compare(string a, string b)
        {
            a = a ?? ""; b = b ?? "";
            int i = 0, j = 0;
            while (i < a.Length && j < b.Length)
            {
                if (char.IsDigit(a[i]) && char.IsDigit(b[j]))
                {
                    int si = i, sj = j;
                    while (i < a.Length && char.IsDigit(a[i])) i++;
                    while (j < b.Length && char.IsDigit(b[j])) j++;
                    string na = a.Substring(si, i - si).TrimStart('0'), nb = b.Substring(sj, j - sj).TrimStart('0');
                    if (na.Length != nb.Length) return na.Length < nb.Length ? -1 : 1;
                    int digits = string.CompareOrdinal(na, nb);
                    if (digits != 0) return digits < 0 ? -1 : 1;
                }
                else
                {
                    int chars = string.CompareOrdinal(a, i, b, j, 1);
                    if (chars != 0) return chars < 0 ? -1 : 1;
                    i++; j++;
                }
            }
            return (a.Length - i).CompareTo(b.Length - j);
        }
    }
}
