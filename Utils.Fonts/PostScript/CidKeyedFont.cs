using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using Utils.IO.Serialization;

namespace Utils.Fonts.PostScript;

/// <summary>
/// Very small loader for CID-Keyed Type&#160;1 PostScript fonts. Only a subset
/// of the format is implemented. Refer to
/// <see href="https://adobe-type-tools.github.io/font-tech-notes/pdfs/5014.CIDFont_Spec.pdf">Adobe Technical Note 5014</see>
/// for the full specification.
/// </summary>
public class CidKeyedFont : IFont
{
    /// <summary>Standard number of font units per em for CID-keyed Type 1 fonts.</summary>
    private const float CidUnitsPerEm = 1000f;

    /// <summary>Glyph table indexed by CID.</summary>
    private readonly Dictionary<int, PostScriptGlyph> _glyphs;

    /// <summary>Upper Y of the font bounding box (ascent), in font units. Zero when not declared.</summary>
    private float _fontBBoxUry;

    /// <summary>
    /// Initializes a new instance with the specified glyph collection.
    /// </summary>
    /// <param name="glyphs">Mapping from CID to glyph.</param>
    private CidKeyedFont(Dictionary<int, PostScriptGlyph> glyphs)
    {
        _glyphs = glyphs;
    }

    /// <inheritdoc />
    /// <remarks>
    /// Glyphs are looked up by their character code treated as CID. Glyphs are stored internally by
    /// CID (<see cref="int"/>, which may exceed <see cref="ushort.MaxValue"/>), but this method takes
    /// a <see cref="char"/> -- a limitation of the <see cref="IFont"/> interface, not of this class --
    /// so CIDs above 0xFFFF can never be reached through this API.
    /// </remarks>
    public IGlyph? GetGlyph(char c) => _glyphs.TryGetValue(c, out var g) ? g : null;

    /// <inheritdoc />
    /// <remarks>No kerning data is parsed from the font.</remarks>
    public float GetSpacingCorrection(char before, char after) => 0f;

    /// <inheritdoc />
    public float Scale => 100f / CidUnitsPerEm;

    /// <inheritdoc />
    public float BaseLineY => 70f + _fontBBoxUry * Scale;

    /// <summary>
    /// Loads a CID-Keyed PostScript Type&#160;1 <em>PFA</em> font stream.
    /// </summary>
    /// <param name="stream">ASCII Type&#160;1 font stream.</param>
    /// <returns>A new <see cref="CidKeyedFont"/>.</returns>
    public static CidKeyedFont LoadPfa(Stream stream)
    {
        using var reader = new StreamReader(stream, Encoding.ASCII);
        string pfaText = reader.ReadToEnd();
        int eexecIndex = pfaText.IndexOf("eexec", StringComparison.OrdinalIgnoreCase);
        if (eexecIndex < 0)
            throw new InvalidDataException("Invalid PFA file: missing eexec section");
        float fontBBoxUry = ParseFontBBoxUry(pfaText[..eexecIndex]);
        eexecIndex += 5;
        var hexBuilder = new StringBuilder();
        for (int i = eexecIndex; i < pfaText.Length; i++)
        {
            char c = pfaText[i];
            if (char.IsWhiteSpace(c))
                continue;
            if (pfaText.AsSpan(i).StartsWith("cleartomark"))
                break;
            if (Uri.IsHexDigit(c))
                hexBuilder.Append(c);
        }
        byte[] encrypted = PostScriptFont.ConvertHex(hexBuilder.ToString());
        byte[] decrypted = PostScriptFont.DecryptType1(encrypted, 55665, 4);
        string decryptedText = Encoding.ASCII.GetString(decrypted);
        var font = ParseCidType1(decryptedText);
        font._fontBBoxUry = fontBBoxUry;
        return font;
    }

    /// <summary>
    /// Extracts the <c>ury</c> (ascent) value from a <c>/FontBBox [llx lly urx ury]</c>
    /// declaration.  Returns zero when no declaration is found.
    /// </summary>
    /// <param name="text">PostScript source text to search.</param>
    private static float ParseFontBBoxUry(string text)
    {
        var m = Regex.Match(
            text,
            @"/FontBBox\s*\[\s*-?\d+(?:\.\d+)?\s+-?\d+(?:\.\d+)?\s+-?\d+(?:\.\d+)?\s+(-?\d+(?:\.\d+)?)\s*\]");
        return m.Success ? float.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture) : 0f;
    }

    /// <summary>
    /// Loads a CID-Keyed PostScript Type&#160;1 <em>PFB</em> font using a
    /// <see cref="Reader"/>. Blocks are concatenated and converted to the
    /// ASCII representation consumed by the <see cref="LoadPfa"/> method.
    /// </summary>
    /// <param name="reader">Reader providing PFB data.</param>
    /// <returns>A new <see cref="CidKeyedFont"/>.</returns>
    public static CidKeyedFont LoadPfb(Reader reader)
    {
        var sb = new StringBuilder();
        while (true)
        {
            int marker = reader.ReadByte();
            if (marker != 0x80)
                throw new InvalidDataException("Invalid PFB marker");
            int type = reader.ReadByte();
            if (type == 3)
                break;
            int len = reader.Read<int>();
            byte[] data = reader.ReadBytes(len);
            switch (type)
            {
                case 1:
                    sb.Append(Encoding.ASCII.GetString(data));
                    break;
                case 2:
                    foreach (byte b in data)
                        sb.AppendFormat("{0:X2}", b);
                    break;
                default:
                    throw new InvalidDataException($"Unknown PFB block type {type}");
            }
        }
        using var ms = new MemoryStream(Encoding.ASCII.GetBytes(sb.ToString()));
        return LoadPfa(ms);
    }

    /// <summary>
    /// Loads a CID-Keyed PostScript Type&#160;1 <em>PFB</em> font stream.
    /// </summary>
    /// <param name="stream">Binary PFB font data.</param>
    /// <returns>A new <see cref="CidKeyedFont"/>.</returns>
    public static CidKeyedFont LoadPfb(Stream stream)
    {
        var reader = new Reader(stream);
        return LoadPfb(reader);
    }

    /// <summary>
    /// Writes ASCII Type&#160;1 content to the binary <em>PFB</em> format using a
    /// <see cref="Writer"/>.
    /// </summary>
    /// <param name="ascii">Plain ASCII Type&#160;1 data.</param>
    /// <param name="writer">Destination binary writer.</param>
    public static void WritePfb(string ascii, Writer writer)
    {
        PostScriptFont.WritePfb(ascii, writer);
    }

    /// <summary>
    /// Writes ASCII Type&#160;1 content to the binary <em>PFB</em> format.
    /// </summary>
    /// <param name="ascii">Plain ASCII Type&#160;1 data.</param>
    /// <param name="stream">Destination stream.</param>
    public static void WritePfb(string ascii, Stream stream)
    {
        var writer = new Writer(stream);
        WritePfb(ascii, writer);
    }

    /// <summary>
    /// Parses the decrypted portion of a CID-keyed Type&#160;1 font.
    /// </summary>
    /// <param name="text">ASCII text after eexec decryption.</param>
    /// <returns>Constructed <see cref="CidKeyedFont"/>.</returns>
    private static CidKeyedFont ParseCidType1(string text)
    {
        Dictionary<int, PostScriptGlyph> glyphs = new();
        int lenIV = 4;
        var mLenIv = Regex.Match(text, @"/lenIV\s+(\d+)");
        if (mLenIv.Success)
            lenIV = int.Parse(mLenIv.Groups[1].Value, CultureInfo.InvariantCulture);

        var csMatch = Regex.Match(text, @"/CharStrings\s+\d+\s+dict\s+dup\s+begin(?<cs>.*)end", RegexOptions.Singleline);
        if (!csMatch.Success)
            return new CidKeyedFont(glyphs);
        var csSection = csMatch.Groups["cs"].Value;
        var glyphRegex = new Regex(@"(?<cid>\d+)\s+(?<len>\d+)\s+RD\s*(?<data>[0-9A-Fa-f]+)\s+ND", RegexOptions.Singleline);
        foreach (Match g in glyphRegex.Matches(csSection))
        {
            int cid = int.Parse(g.Groups["cid"].Value, CultureInfo.InvariantCulture);
            int len = int.Parse(g.Groups["len"].Value, CultureInfo.InvariantCulture);
            string hex = g.Groups["data"].Value;
            byte[] data = PostScriptFont.ConvertHex(hex);
            byte[] plain = PostScriptFont.DecryptType1(data, 4330, lenIV).Take(len).ToArray();
            var commands = PostScriptFont.ParseCharString(plain, out float width, out float height, out float baseLine);
            glyphs[cid] = new PostScriptGlyph(width, height, baseLine, commands);
        }
        return new CidKeyedFont(glyphs);
    }
}
