using System.Globalization;
using System.Text;

namespace Fluid.Utils;

/// <summary>
/// Converts a text to a handle like Shopify's <c>handleize</c> filter.
/// </summary>
/// <remarks>
/// The filter is not part of the Liquid gem. This follows <c>StringUtils.to_utf8_handle</c> in
/// https://github.com/Shopify/liquid-spec/blob/970db3d96cccabfcc144671a0edec3ac48e85e5d/lib/liquid/spec/test_filters.rb
/// (MIT). Both were compared for every code point, and only differ for the ones that Unicode added since the version
/// Ruby uses (15.0 in Ruby 3.4).
/// </remarks>
internal static class ShopifyHandle
{
    private const char Separator = '-';

    public static string Create(string value)
    {
        if (!LiquidCase.IsAscii(value))
        {
            value = Compose(LiquidCase.ToLower(value, CultureInfo.InvariantCulture));
        }

        var result = new ValueStringBuilder(stackalloc char[256]);
        var separate = false;
        var width = 1;

        for (var i = 0; i < value.Length; i += width)
        {
            var c = value[i];
            width = CodePoints.Width(value, i);

            // These are removed without separating words: "men's" is "mens".
            if (c is '\'' or '"' or '(' or ')' or '[' or ']')
            {
                continue;
            }

            if (!IsKept(value, i))
            {
                // Written before the next character that is kept, so that there is a single one between words, and none
                // at the start or the end.
                separate = result.Length != 0;
                continue;
            }

            if (separate)
            {
                result.Append(Separator);
                separate = false;
            }

            if (c is >= 'A' and <= 'Z')
            {
                result.Append((char)(c | 0x20));
            }
            else if (c >= 0x80 && Transliterate(c) is { } ascii)
            {
                result.Append(ascii);
            }
            else
            {
                result.Append(value.AsSpan(i, width));
            }
        }

        return result.ToString();
    }

    private static string Compose(string value)
    {
        try
        {
            return value.Normalize(NormalizationForm.FormC);
        }
        catch (ArgumentException)
        {
            // Text with a lone surrogate can't be normalized
            return value;
        }
    }

    /// <summary>
    /// Whether the code point at an index is a word character, like <c>\p{Word}</c> in Ruby, or an emoji.
    /// </summary>
    private static bool IsKept(string value, int index)
    {
        var c = value[index];

        if (c < 0x80)
        {
            return c is (>= 'a' and <= 'z') or (>= 'A' and <= 'Z') or (>= '0' and <= '9') or '_';
        }

        switch (CharUnicodeInfo.GetUnicodeCategory(value, index))
        {
            case UnicodeCategory.UppercaseLetter:
            case UnicodeCategory.LowercaseLetter:
            case UnicodeCategory.TitlecaseLetter:
            case UnicodeCategory.ModifierLetter:
            case UnicodeCategory.OtherLetter:
            case UnicodeCategory.NonSpacingMark:
            case UnicodeCategory.SpacingCombiningMark:
            case UnicodeCategory.EnclosingMark:
            case UnicodeCategory.DecimalDigitNumber:
            case UnicodeCategory.LetterNumber:
            case UnicodeCategory.ConnectorPunctuation:
                return true;

            case UnicodeCategory.Surrogate:
                return false;

            default:
                return IsInRanges(OtherKeptRanges, char.ConvertToUtf32(value, index));
        }
    }

    private static bool IsInRanges(ReadOnlySpan<int> ranges, int codePoint)
    {
        var low = 0;
        var high = ranges.Length / 2 - 1;

        while (low <= high)
        {
            var middle = (low + high) / 2;

            if (codePoint < ranges[middle * 2])
            {
                high = middle - 1;
            }
            else if (codePoint > ranges[middle * 2 + 1])
            {
                low = middle + 1;
            }
            else
            {
                return true;
            }
        }

        return false;
    }

    private static string Transliterate(char c)
    {
        return c switch
        {
            'à' or 'á' or 'â' or 'ã' or 'ä' or 'å' or 'ā' or 'ă' or 'ą' => "a",
            'æ' => "ae",
            'ç' or 'ć' or 'ĉ' or 'ċ' or 'č' => "c",
            'ð' or 'ď' or 'đ' => "d",
            'è' or 'é' or 'ê' or 'ë' or 'ē' or 'ĕ' or 'ė' or 'ę' or 'ě' => "e",
            'ĝ' or 'ğ' or 'ġ' or 'ģ' => "g",
            'ĥ' or 'ħ' => "h",
            'ì' or 'í' or 'î' or 'ï' or 'ĩ' or 'ī' or 'ĭ' or 'į' or 'ı' => "i",
            'ĳ' => "ij",
            'ĵ' => "j",
            'ķ' or 'ĸ' => "k",
            'ĺ' or 'ļ' or 'ľ' or 'ŀ' or 'ł' => "l",
            'ñ' or 'ń' or 'ņ' or 'ň' or 'ŉ' => "n",
            'ŋ' => "ng",
            'ò' or 'ó' or 'ô' or 'õ' or 'ö' or 'ø' or 'ō' or 'ŏ' or 'ő' => "o",
            'œ' => "oe",
            'ŕ' or 'ŗ' or 'ř' => "r",
            'ś' or 'ŝ' or 'ş' or 'š' => "s",
            'ß' => "ss",
            'ţ' or 'ť' or 'ŧ' => "t",
            'þ' => "th",
            'ù' or 'ú' or 'û' or 'ü' or 'ũ' or 'ū' or 'ŭ' or 'ů' or 'ű' or 'ų' => "u",
            'ŵ' => "w",
            'ý' or 'ÿ' or 'ŷ' => "y",
            'ź' or 'ż' or 'ž' => "z",
            _ => null,
        };
    }

    // The first and last code points of each range of characters that are kept in spite of their category: the emojis
    // Shopify lists, the circled letters and the zero-width joiners, which are word characters in Ruby.
    private static ReadOnlySpan<int> OtherKeptRanges =>
    [
        0xA9, 0xA9, 0xAE, 0xAE, 0x200C, 0x200D, 0x203C, 0x203C, 0x2049, 0x2049, 0x2122, 0x2122,
        0x2139, 0x2139, 0x2194, 0x2199, 0x21A9, 0x21AA, 0x231A, 0x231B, 0x2328, 0x2328, 0x23CF, 0x23CF,
        0x23E9, 0x23F3, 0x23F8, 0x23FA, 0x24B6, 0x24E9, 0x25AA, 0x25AB, 0x25B6, 0x25B6, 0x25C0, 0x25C0,
        0x25FB, 0x25FE, 0x2600, 0x2604, 0x260E, 0x260E, 0x2611, 0x2611, 0x2614, 0x2615, 0x2618, 0x2618,
        0x261D, 0x261D, 0x2620, 0x2620, 0x2622, 0x2623, 0x2626, 0x2626, 0x262A, 0x262A, 0x262E, 0x262F,
        0x2638, 0x263A, 0x2648, 0x2653, 0x2660, 0x2660, 0x2663, 0x2663, 0x2665, 0x2666, 0x2668, 0x2668,
        0x267B, 0x267B, 0x267F, 0x267F, 0x2692, 0x2694, 0x2696, 0x2697, 0x2699, 0x2699, 0x269B, 0x269C,
        0x26A0, 0x26A1, 0x26AA, 0x26AB, 0x26B0, 0x26B1, 0x26BD, 0x26BE, 0x26C4, 0x26C5, 0x26C8, 0x26C8,
        0x26CE, 0x26CF, 0x26D1, 0x26D1, 0x26D3, 0x26D4, 0x26E9, 0x26EA, 0x26F0, 0x26F5, 0x26F7, 0x26FA,
        0x26FD, 0x26FD, 0x2702, 0x2702, 0x2705, 0x2705, 0x2708, 0x270D, 0x270F, 0x270F, 0x2712, 0x2712,
        0x2714, 0x2714, 0x2716, 0x2716, 0x271D, 0x271D, 0x2721, 0x2721, 0x2728, 0x2728, 0x2733, 0x2734,
        0x2744, 0x2744, 0x2747, 0x2747, 0x274C, 0x274C, 0x274E, 0x274E, 0x2753, 0x2755, 0x2757, 0x2757,
        0x2763, 0x2764, 0x2795, 0x2797, 0x27A1, 0x27A1, 0x27B0, 0x27B0, 0x27BF, 0x27BF, 0x2934, 0x2935,
        0x2B05, 0x2B07, 0x2B1B, 0x2B1C, 0x2B50, 0x2B50, 0x2B55, 0x2B55, 0x3030, 0x3030, 0x303D, 0x303D,
        0x3297, 0x3297, 0x3299, 0x3299, 0x1F004, 0x1F004, 0x1F0CF, 0x1F0CF, 0x1F130, 0x1F149, 0x1F150, 0x1F169,
        0x1F170, 0x1F189, 0x1F18E, 0x1F18E, 0x1F191, 0x1F19A, 0x1F201, 0x1F202, 0x1F21A, 0x1F21A, 0x1F22F, 0x1F22F,
        0x1F232, 0x1F23A, 0x1F250, 0x1F251, 0x1F300, 0x1F321, 0x1F324, 0x1F393, 0x1F396, 0x1F397, 0x1F399, 0x1F39B,
        0x1F39E, 0x1F3F0, 0x1F3F3, 0x1F3F5, 0x1F3F7, 0x1F4FD, 0x1F4FF, 0x1F53D, 0x1F549, 0x1F54E, 0x1F550, 0x1F567,
        0x1F56F, 0x1F570, 0x1F573, 0x1F579, 0x1F587, 0x1F587, 0x1F58A, 0x1F58D, 0x1F590, 0x1F590, 0x1F595, 0x1F596,
        0x1F5A5, 0x1F5A5, 0x1F5A8, 0x1F5A8, 0x1F5B1, 0x1F5B2, 0x1F5BC, 0x1F5BC, 0x1F5C2, 0x1F5C4, 0x1F5D1, 0x1F5D3,
        0x1F5DC, 0x1F5DE, 0x1F5E1, 0x1F5E1, 0x1F5E3, 0x1F5E3, 0x1F5EF, 0x1F5EF, 0x1F5F3, 0x1F5F3, 0x1F5FA, 0x1F64F,
        0x1F680, 0x1F6C5, 0x1F6CB, 0x1F6D0, 0x1F6E0, 0x1F6E5, 0x1F6E9, 0x1F6E9, 0x1F6EB, 0x1F6EC, 0x1F6F0, 0x1F6F0,
        0x1F6F3, 0x1F6F3, 0x1F910, 0x1F918, 0x1F980, 0x1F984, 0x1F9C0, 0x1F9C0,
    ];
}
