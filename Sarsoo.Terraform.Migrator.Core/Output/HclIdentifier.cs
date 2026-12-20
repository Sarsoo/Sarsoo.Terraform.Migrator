using System.Globalization;
using System.Text;

namespace Sarsoo.Terraform.Migrator.Core.Output;

internal static class HclIdentifier
{
    public static bool IsValid(string value)
    {
        if (string.IsNullOrEmpty(value))
        {
            return false;
        }

        var first = true;
        foreach (var rune in value.EnumerateRunes())
        {
            if (first)
            {
                if (!IsStart(rune))
                {
                    return false;
                }

                first = false;
                continue;
            }

            if (!IsContinuation(rune))
            {
                return false;
            }
        }

        return true;
    }

    public static bool IsStart(Rune rune)
    {
        return IsLetter(Rune.GetUnicodeCategory(rune)) || rune.Value == '_';
    }

    public static bool IsContinuation(Rune rune)
    {
        var category = Rune.GetUnicodeCategory(rune);
        return IsLetter(category)
            || category == UnicodeCategory.DecimalDigitNumber
            || category == UnicodeCategory.NonSpacingMark
            || category == UnicodeCategory.SpacingCombiningMark
            || category == UnicodeCategory.ConnectorPunctuation
            || rune.Value == '-';
    }

    private static bool IsLetter(UnicodeCategory category)
    {
        return category is
            UnicodeCategory.UppercaseLetter
            or UnicodeCategory.LowercaseLetter
            or UnicodeCategory.TitlecaseLetter
            or UnicodeCategory.ModifierLetter
            or UnicodeCategory.OtherLetter
            or UnicodeCategory.LetterNumber;
    }
}
