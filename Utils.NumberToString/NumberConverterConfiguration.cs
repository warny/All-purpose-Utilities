using System;
using System.ComponentModel;
using System.Xml;
using System.Xml.Serialization;
using Utils.Range;

namespace Utils.NumberToString;

/// <summary>
/// Represents the root configuration element that aggregates number conversion definitions for multiple languages.
/// </summary>
[XmlRoot]
public class Numbers
{
    /// <summary>
    /// Gets or sets the language-specific conversion definitions.
    /// </summary>
    [XmlElement(ElementName = "Language")]
    public List<LanguageType> Languages { get; set; } = null!;
}

/// <summary>
/// Describes a fixed mapping between a numeric value and its literal representation.
/// </summary>
public class NumberType
{
    /// <summary>
    /// Gets or sets the numeric value represented by the entry.
    /// </summary>
    [XmlAttribute("value")]
    public long Value { get; set; }

    /// <summary>
    /// Gets or sets the literal value rendered for <see cref="Value"/>.
    /// </summary>
    [XmlAttribute("string")]
    public string StringValue { get; set; } = null!;

    /// <inheritdoc />
    public override string ToString() => $"N : {Value} => {StringValue}";
}

/// <summary>
/// A variant node inside a form-producing element (<c>&lt;Replacement&gt;</c>,
/// <c>&lt;OrdinalException&gt;</c>, <c>&lt;Ordinal&gt;</c>).
/// Plays two roles depending on whether <see cref="Forms"/> is present:
/// <list type="bullet">
///   <item><term>Intermediate node</term><description>
///     <see cref="DimensionType"/> + <see cref="VariantValue"/> add one constraint;
///     child <c>&lt;Variant&gt;</c> elements cascade further constraints.
///   </description></item>
///   <item><term>Leaf node</term><description>
///     <see cref="DimensionType"/> + <see cref="Forms"/> provide one output form per
///     dimension value in the order declared by the matching <c>&lt;Dimension&gt;</c>
///     element. Empty entries are skipped.
///   </description></item>
/// </list>
/// All (constraints, form) pairs are collected at load time and merged by constraint set
/// into <c>OrdinalVariantRule</c> or <c>VariantRule</c> entries — no runtime changes required.
/// </summary>
public class FormVariantType
{
    /// <summary>Gets or sets explicit precedence for the generated conditional form.</summary>
    [XmlAttribute("priority")]
    public int Priority { get; set; }
    /// <summary>Canonical dimension name this node targets (e.g. <c>"gender"</c>, <c>"case"</c>).</summary>
    [XmlAttribute("type")]
    public string? DimensionType { get; set; }

    /// <summary>
    /// Single dimension value for an intermediate node.
    /// Used together with child <c>&lt;Variant&gt;</c> elements.
    /// Omit on leaf nodes that use <see cref="Forms"/> instead.
    /// </summary>
    [XmlAttribute("variant")]
    public string? VariantValue { get; set; }

    /// <summary>
    /// Comma-separated positional output forms for a leaf node, one per dimension value
    /// in <c>&lt;Dimension&gt;</c> declaration order. Empty entries produce no rule.
    /// </summary>
    [XmlAttribute("forms")]
    public string? Forms { get; set; }

    /// <summary>
    /// Single output form for the specific dimension value named by <see cref="VariantValue"/>.
    /// Shorthand for single-value overrides without listing all positional forms.
    /// Requires <see cref="VariantValue"/> to be set.
    /// </summary>
    [XmlAttribute("value")]
    public string? Value { get; set; }


    /// <summary>Nested sub-variants that cascade additional constraints.</summary>
    [XmlElement("Variant")]
    public List<FormVariantType>? NestedVariants { get; set; }
}

/// <summary>
/// Describes a single ordinal exception that maps an integer to its ordinal text.
/// </summary>
public class OrdinalExceptionType
{
    /// <summary>Gets or sets the numeric value of the exception.</summary>
    [XmlAttribute("value")]
    public long Value { get; set; }

    /// <summary>
    /// Gets or sets the base ordinal text for <see cref="Value"/> (default variant).
    /// May be <see langword="null"/> when all forms are declared via <see cref="FormVariants"/>.
    /// </summary>
    [XmlAttribute("string")]
    public string? StringValue { get; set; }

    /// <summary>
    /// Per-dimension-value form declarations expanded at load time into <c>OrdinalVariantRule</c>
    /// entries (see <see cref="FormVariantType"/>).
    /// </summary>
    [XmlElement("Variant")]
    public List<FormVariantType>? FormVariants { get; set; }
}

/// <summary>
/// Describes a word-level transformation rule for ordinal conversion: when the last
/// word of a cardinal equals <see cref="From"/>, it is replaced with <see cref="To"/>.
/// </summary>
public class OrdinalRuleType
{
    /// <summary>Gets or sets the cardinal word to match.</summary>
    [XmlAttribute("from")]
    public string From { get; set; } = null!;

    /// <summary>
    /// Gets or sets the base ordinal replacement word (default variant).
    /// May be <see langword="null"/> when all forms are declared via <see cref="FormVariants"/>.
    /// </summary>
    [XmlAttribute("to")]
    public string? To { get; set; }

    /// <summary>
    /// Per-dimension-value form declarations expanded at load time into <c>OrdinalVariantRule</c>
    /// word-rule entries (see <see cref="FormVariantType"/>).
    /// </summary>
    [XmlElement("Variant")]
    public List<FormVariantType>? FormVariants { get; set; }
}

/// <summary>
/// Holds the complete ordinal configuration for a language: whole-number exceptions,
/// word-level transformation rules, and a default suffix.
/// </summary>
public class OrdinalsType
{
    /// <summary>
    /// Gets or sets the suffix appended to the last word of the cardinal when no rule matches.
    /// </summary>
    [XmlAttribute("suffix")]
    public string Suffix { get; set; } = null!;

    /// <summary>
    /// Gets or sets the trailing string to remove from the last word before appending the suffix.
    /// When set, the suffix is stripped from the end of the last word only if it ends with this value.
    /// </summary>
    [XmlAttribute("removeTrailing")]
    public string? RemoveTrailing { get; set; }

    /// <summary>
    /// Gets or sets the prefix prepended to the whole ordinal result (e.g. "第" for Chinese).
    /// </summary>
    [XmlAttribute("prefix")]
    public string? Prefix { get; set; }

    /// <summary>
    /// Gets or sets integer-level ordinal exceptions (e.g. 1 → "premier" in French).
    /// These take priority over word-level rules.
    /// </summary>
    [XmlElement("OrdinalException")]
    public List<OrdinalExceptionType> Exceptions { get; set; } = null!;

    /// <summary>
    /// Gets or sets the word-level ordinal rules applied to the last word of the cardinal.
    /// </summary>
    [XmlElement("Ordinal")]
    public List<OrdinalRuleType> Rules { get; set; } = null!;

    /// <summary>
    /// Gets or sets the stem rules that rewrite the ending of the last word before the ordinal
    /// suffix is appended (see <see cref="OrdinalStemType"/>).
    /// </summary>
    [XmlElement("OrdinalStem")]
    public List<OrdinalStemType>? Stems { get; set; }

    /// <summary>
    /// Gets or sets the ordinal-only replacements applied to the assembled cardinal before the
    /// ordinal transformation (they never affect cardinal conversions).
    /// </summary>
    [XmlElement("Replacement")]
    public List<ReplacementType>? Replacements { get; set; }

    /// <summary>
    /// Gets or sets the rules forming the ordinal of round scale values from the scale noun
    /// (see <see cref="OrdinalScaleType"/>).
    /// </summary>
    [XmlElement("OrdinalScale")]
    public List<OrdinalScaleType>? ScaleRules { get; set; }

    /// <summary>
    /// Gets or sets the rules composing analytic ordinals from the ordinals of the numeric head and
    /// tail (see <see cref="OrdinalCompositionType"/>).
    /// </summary>
    [XmlElement("OrdinalComposition")]
    public List<OrdinalCompositionType>? CompositionRules { get; set; }

    /// <summary>
    /// Gets or sets the container for variant-specific ordinal blocks.
    /// </summary>
    [XmlElement("OrdinalVariants")]
    public OrdinalVariants? OrdinalVariantsContainer { get; set; }
}

/// <summary>
/// XML element <c>&lt;OrdinalStem from="..." to="..." /&gt;</c>: when the last word that receives the
/// ordinal suffix ends with <see cref="From"/>, that ending is replaced with <see cref="To"/> before
/// the suffix is appended. Projected into <see cref="OrdinalStemRule"/>.
/// </summary>
public class OrdinalStemType
{
    /// <summary>Gets or sets the ending to match (required, non-empty).</summary>
    [XmlAttribute("from")]
    public string? From { get; set; }

    /// <summary>Gets or sets the replacement ending (required, may be empty).</summary>
    [XmlAttribute("to")]
    public string? To { get; set; }
}

/// <summary>
/// XML element <c>&lt;OrdinalScale scales="..." multiplierSeparator="..." /&gt;</c>: the ordinal of a
/// round value at one of the covered scales is formed on the singular scale noun, the multiplier one
/// being dropped. Projected into <see cref="OrdinalScaleRule"/>.
/// </summary>
public class OrdinalScaleType
{
    /// <summary>Gets or sets the covered scale indices, in range syntax (required).</summary>
    [XmlAttribute("scales")]
    public string? Scales { get; set; }

    /// <summary>Gets or sets the text between the multiplier and the scale noun (required, may be empty).</summary>
    [XmlAttribute("multiplierSeparator")]
    public string? MultiplierSeparator { get; set; }
}

/// <summary>
/// XML element <c>&lt;OrdinalComposition for="..." divisor="..." separator="..." /&gt;</c>: the ordinal
/// of a covered value is ordinal(head) + separator + ordinal(tail), split numerically by the divisor.
/// Projected into <see cref="OrdinalCompositionRule"/>.
/// </summary>
public class OrdinalCompositionType
{
    /// <summary>Gets or sets the covered values, in range syntax (required).</summary>
    [XmlAttribute("for")]
    public string? For { get; set; }

    /// <summary>Gets or sets the divisor separating head and tail (required, at least 2).</summary>
    [XmlAttribute("divisor")]
    public long Divisor { get; set; }

    /// <summary>Gets or sets the text between the two ordinals (required, may be empty).</summary>
    [XmlAttribute("separator")]
    public string? Separator { get; set; }
}

/// <summary>
/// Container element <c>&lt;OrdinalVariants&gt;</c> that groups variant-specific ordinal override
/// blocks. Each child <c>&lt;Variant&gt;</c> targets one dimension and can contain nested
/// <c>&lt;Variant&gt;</c> elements to express cascaded multi-dimension constraints.
/// </summary>
public class OrdinalVariants
{
    /// <summary>Gets or sets the variant blocks inside this container.</summary>
    [XmlElement("Variant")]
    public List<OrdinalVariantElementType>? Variants { get; set; }
}

/// <summary>
/// A single <c>&lt;Variant&gt;</c> inside <c>&lt;OrdinalVariants&gt;</c>: declares one constraint
/// via <see cref="DimensionType"/> + <see cref="VariantValue"/>, optional suffix/removeTrailing
/// overrides, ordinal exceptions, word rules, and nested sub-variants for cascaded constraints.
/// </summary>
public class OrdinalVariantElementType
{
    /// <summary>Gets or sets explicit precedence after specificity.</summary>
    [XmlAttribute("priority")]
    public int Priority { get; set; }
    /// <summary>The canonical dimension name this constraint targets (e.g. "gender", "case").</summary>
    [XmlAttribute("type")]
    public string? DimensionType { get; set; }

    /// <summary>The value that must be active for this variant to apply (e.g. "femenino").</summary>
    [XmlAttribute("variant")]
    public string? VariantValue { get; set; }

    /// <summary>
    /// Comma-separated list of dimension values; alternative to <see cref="VariantValue"/>.
    /// One rule is emitted per value, all sharing the same body.
    /// Takes priority over <see cref="VariantValue"/> when both are present.
    /// </summary>
    [XmlAttribute("values")]
    public string? VariantValues { get; set; }

    /// <summary>Suffix override for this variant; falls back to the base suffix when absent.</summary>
    [XmlAttribute("suffix")]
    public string? Suffix { get; set; }

    /// <summary>RemoveTrailing override for this variant; falls back to the base value when absent.</summary>
    [XmlAttribute("removeTrailing")]
    public string? RemoveTrailing { get; set; }

    /// <summary>Variant-specific whole-number exceptions (checked before base exceptions).</summary>
    [XmlElement("OrdinalException")]
    public List<OrdinalExceptionType>? Exceptions { get; set; }

    /// <summary>Variant-specific word-level rules (checked before base word rules).</summary>
    [XmlElement("Ordinal")]
    public List<OrdinalRuleType>? Rules { get; set; }

    /// <summary>Variant-specific ordinal-only replacements, applied after the base ordinal replacements.</summary>
    [XmlElement("Replacement")]
    public List<ReplacementType>? Replacements { get; set; }

    /// <summary>
    /// Nested sub-variants that inherit this variant's constraint and add further constraints.
    /// Used to express combinations without listing all attribute permutations at a flat level.
    /// </summary>
    [XmlElement("Variant")]
    public List<OrdinalVariantElementType>? NestedVariants { get; set; }
}

/// <summary>
/// Collection wrapper for <see cref="NumberType"/> records to simplify XML serialization.
/// </summary>
[XmlRoot("NumberList")]
public class NumberListType
{
    /// <summary>
    /// Gets or sets the list of numeric exceptions defined for the language.
    /// </summary>
    [XmlElement("Number")]
    public List<NumberType> Numbers { get; set; } = null!;
}

/// <summary>
/// Describes how a specific digit should be rendered and composed within a number name.
/// </summary>
public class DigitType
{
    /// <summary>
    /// Gets or sets the numeric digit represented by this entry.
    /// </summary>
    [XmlAttribute("digit")]
    public long Digit { get; set; }

    /// <summary>
    /// Gets or sets the literal representation of the digit.
    /// </summary>
    [XmlAttribute("string")]
    public string StringValue { get; set; } = null!;

    /// <summary>
    /// Gets or sets the optional template used to build composite number names.
    /// </summary>
    [XmlAttribute("buildString")]
    public string? BuildString { get; set; }

    /// <summary>
    /// Gets or sets the optional literal used instead of <see cref="StringValue"/> when a higher digit of the
    /// number (of the same group or of a higher group) is non-zero. <see langword="null"/> keeps
    /// <see cref="StringValue"/> in every position.
    /// </summary>
    [XmlAttribute("innerString")]
    public string? InnerString { get; set; }

    /// <summary>
    /// Gets or sets the optional template used instead of <see cref="BuildString"/> when a higher digit of the
    /// number (of the same group or of a higher group) is non-zero, e.g. the zero hundreds of a group that
    /// follows the thousands (Vietnamese <c>không trăm *</c>) or a skipped position marked by a zero word
    /// (Chinese <c>零*</c>). <see langword="null"/> keeps <see cref="BuildString"/> in every position.
    /// </summary>
    [XmlAttribute("innerBuildString")]
    public string? InnerBuildString { get; set; }

    /// <summary>
    /// Gets or sets the optional derivational base of the digit: the literal used instead of
    /// <see cref="StringValue"/> (and of <see cref="InnerString"/>) when the digit stands alone at the end of
    /// the constituent an ordinal is derived from, i.e. the lowest group of a cardinal-based ordinal or the
    /// multiplier of a round scale ordinal (French <c>deux cents</c> → <c>deux cent</c> → <c>deux centième</c>).
    /// <see langword="null"/> keeps <see cref="StringValue"/>; an empty or blank value is rejected.
    /// Never used outside ordinals.
    /// </summary>
    [XmlAttribute("ordinalBaseString")]
    public string? OrdinalBaseString { get; set; }

    /// <summary>
    /// Gets or sets the morphological fusion rules applied when this digit is composed with the
    /// text of its lower sub-group (see <see cref="FusionType"/>). <see langword="null"/> or empty
    /// means the digit always composes through <see cref="BuildString"/>.
    /// </summary>
    /// <remarks>
    /// The converter compiles these rules into an immutable snapshot at construction; mutating the
    /// list afterwards has no effect on an existing converter.
    /// </remarks>
    [XmlElement("Fusion")]
    public List<FusionType>? Fusions { get; set; }

    /// <summary>
    /// Initializes a new instance of the <see cref="DigitType"/> class for XML serialization.
    /// </summary>
    public DigitType()
    {
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="DigitType"/> class with explicit mapping information.
    /// </summary>
    /// <param name="digit">The digit described by the entry.</param>
    /// <param name="stringValue">The literal representation of the digit.</param>
    /// <param name="buildString">An optional template for concatenation.</param>
    public DigitType(int digit, string stringValue, string? buildString = null)
    {
        Digit = digit;
        StringValue = stringValue;
        BuildString = buildString;
    }

    /// <summary>
    /// Converts a pair of string values into a <see cref="DigitType"/> instance.
    /// </summary>
    /// <param name="values">The literal text and optional build template.</param>
    /// <returns>A populated digit definition.</returns>
    public static implicit operator DigitType?(string[] values)
    {
        if (values.Length == 0) return null;
        var result = new DigitType();
        result.StringValue = values[0];
        if (values.Length > 1) result.BuildString = values[1];
        return result;
    }

    /// <inheritdoc />
    public override string ToString() => $"D : {Digit} => {StringValue}, {BuildString}";
}

/// <summary>
/// Declares a morphological fusion between a digit (the <em>left</em> constituent) and the already
/// built text of its lower sub-group (the <em>right</em> constituent), e.g. Italian
/// <c>venti + uno → ventuno</c>.
/// </summary>
/// <remarks>
/// <para>
/// When at least one rule of a digit matches the numeric value of the lower sub-group, the two
/// constituents are concatenated directly (<c>left + right</c>) instead of going through
/// <see cref="DigitType.BuildString"/>. Matching rules are cumulative, from the least specific
/// (widest range) to the most specific (narrowest range); a property absent from a more specific
/// rule keeps the value set by a less specific one.
/// </para>
/// <para>
/// On each edge the override (<see cref="Left"/>/<see cref="Right"/>) is applied first, then the
/// removal (<see cref="RemoveLeft"/>/<see cref="RemoveRight"/>). Every attribute that is present
/// must be non-empty.
/// </para>
/// </remarks>
public class FusionType
{
    /// <summary>
    /// Gets or sets the numeric values of the lower sub-group this rule applies to, in the shared
    /// range syntax (<c>1</c>, <c>1,8</c>, <c>1..9</c>, <c>80..89</c>). Required.
    /// </summary>
    [XmlAttribute("for")]
    public string? For { get; set; }

    /// <summary>Gets or sets a suffix removed from the left constituent; the suffix must be present.</summary>
    [XmlAttribute("removeLeft")]
    public string? RemoveLeft { get; set; }

    /// <summary>Gets or sets a prefix removed from the right constituent; the prefix must be present.</summary>
    [XmlAttribute("removeRight")]
    public string? RemoveRight { get; set; }

    /// <summary>Gets or sets a replacement form of the left constituent for this fusion.</summary>
    [XmlAttribute("left")]
    public string? Left { get; set; }

    /// <summary>Gets or sets a replacement form of the right constituent for this fusion.</summary>
    [XmlAttribute("right")]
    public string? Right { get; set; }

    /// <inheritdoc />
    public override string ToString()
        => $"Fusion for={For} removeLeft={RemoveLeft} removeRight={RemoveRight} left={Left} right={Right}";
}

/// <summary>
/// Represents a collection of digit definitions for a particular group of numbers.
/// </summary>
public class DigitListType
{
    /// <summary>
    /// Gets or sets the digits that belong to the list.
    /// </summary>
    [XmlElement("Digit")]
    public List<DigitType> Digits { get; set; } = null!;
}

/// <summary>
/// Holds a list of string replacements applied after number conversion.
/// </summary>
public class ReplacementsListType
{
    /// <summary>
    /// Gets or sets the replacement rules.
    /// </summary>
    [XmlElement("Replacement")]
    public List<ReplacementType> Replacements { get; set; } = null!;
}

/// <summary>
/// Defines a string replacement applied to the generated number name.
/// </summary>
public class ReplacementType
{
    /// <summary>
    /// Gets or sets the text to replace.
    /// </summary>
    [XmlAttribute("oldValue")]
    public string OldValue { get; set; } = null!;

    /// <summary>
    /// Gets or sets the base replacement text (default variant).
    /// May be <see langword="null"/> when all forms are declared via <see cref="FormVariants"/>.
    /// </summary>
    [XmlAttribute("newValue")]
    public string? NewValue { get; set; }

    /// <summary>
    /// Gets or sets the textual scope representation supplied by the configuration.
    /// </summary>
    [XmlAttribute("scope")]
    public string ScopeValue { get; set; } = null!;

    /// <summary>
    /// Gets the parsed scope that determines how the replacement is applied.
    /// </summary>
    [XmlIgnore]
    public ReplacementScope Scope => ParseScope(ScopeValue);

    /// <summary>
    /// Gets or sets the raw string value of the scale level restriction, or
    /// <see langword="null"/> when no restriction is configured.
    /// </summary>
    [XmlAttribute("onScale")]
    public string? OnScaleValue { get; set; }

    /// <summary>
    /// Gets the scale level(s) this replacement is restricted to, or <see langword="null"/>
    /// to apply at all levels. 0 = units group, 1 = thousands, 2 = millions, etc.
    /// Supports range syntax: <c>"1"</c>, <c>"1..3"</c>, <c>"..2"</c>, <c>"1,3.."</c>.
    /// </summary>
    [XmlIgnore]
    public Utils.Range.IntRange<long>? OnScale =>
        OnScaleValue is { Length: > 0 } s ? NumberToStringConverter.ParseRangeExpression(s) : null;

    /// <summary>
    /// Gets or sets the raw value-range expression restricting this rule to specific numeric
    /// group values. Supports comma-separated segments: <c>"1"</c> (exact), <c>"1..3"</c>
    /// (inclusive range), <c>"..5"</c> (≤ 5), <c>"5.."</c> (≥ 5).
    /// <see langword="null"/> when absent (no value restriction).
    /// </summary>
    [XmlAttribute("onValue")]
    public string? OnValueRaw { get; set; }

    /// <summary>
    /// Gets the parsed value-range filter, or <see langword="null"/> when <see cref="OnValueRaw"/> is absent.
    /// </summary>
    [XmlIgnore]
    public Utils.Range.IntRange<long>? OnValue =>
        OnValueRaw is { Length: > 0 } s ? NumberToStringConverter.ParseRangeExpression(s) : null;

    /// <summary>
    /// Per-dimension-value form declarations expanded at load time into <c>VariantRule</c>
    /// replacement entries (see <see cref="FormVariantType"/>).
    /// </summary>
    [XmlElement("Variant")]
    public List<FormVariantType>? FormVariants { get; set; }

    private static ReplacementScope ParseScope(string scope)
    {
        if (string.IsNullOrWhiteSpace(scope))
        {
            return ReplacementScope.Standalone;
        }

        return Enum.TryParse(scope.Trim(), ignoreCase: true, out ReplacementScope parsed)
            ? parsed
            : ReplacementScope.Standalone;
    }
}

/// <summary>
/// Defines how a replacement should be applied to the converted value.
/// </summary>
public enum ReplacementScope
{
    /// <summary>
    /// Indicates that the replacement only applies when the entire value matches the configured phrase.
    /// </summary>
    Standalone,

    /// <summary>
    /// Indicates that the replacement may occur within a larger phrase when the words match.
    /// </summary>
    Anywhere,

    /// <summary>
    /// Indicates that the replacement applies only when <c>oldValue</c> matches the last word of
    /// the text (the part after the last space or hyphen), treating the old value as a word-boundary
    /// suffix rather than a substring.
    /// </summary>
    LastWord,

    /// <summary>
    /// Indicates that the replacement applies only when <c>oldValue</c> matches the beginning of
    /// the text, treating the old value as a word-boundary prefix.
    /// </summary>
    StartsWith,

    /// <summary>
    /// Indicates that the replacement applies only when <c>oldValue</c> matches the end of
    /// the text (similar to <see cref="LastWord"/> but without the word-boundary check).
    /// </summary>
    EndsWith,
}

/// <summary>
/// Declares one dimension of grammatical variation for a language (e.g. "gender" or "case")
/// together with its ordered set of values. The first value is the default when no explicit
/// variant is requested.
/// </summary>
public class VariantDimensionType
{
    /// <summary>Gets or sets the canonical English dimension name (e.g. "gender", "case").</summary>
    [XmlAttribute("name")]
    public string Name { get; set; } = null!;

    /// <summary>
    /// Gets or sets an optional language-specific alias accepted alongside <see cref="Name"/>
    /// in API calls and XML constraints (e.g. "genus" for German, "sijamuoto" for Finnish).
    /// </summary>
    [XmlAttribute("localName")]
    public string? LocalName { get; set; }

    /// <summary>
    /// Gets or sets the comma-separated ordered list of valid values for this dimension
    /// (e.g. "masculin,feminin,neutrum"). The first value is the default.
    /// </summary>
    [XmlAttribute("values")]
    public string ValuesRaw { get; set; } = null!;
}

/// <summary>
/// Describes a morphological variant: one dimension constraint expressed as explicit
/// <c>type</c> (dimension name) and <c>variant</c> (dimension value) attributes, plus
/// replacement rules and optional nested sub-variants for cascaded constraints.
/// </summary>
public class VariantType
{
    /// <summary>Gets or sets composition precedence after specificity.</summary>
    [XmlAttribute("priority")]
    public int Priority { get; set; }
    /// <summary>The canonical dimension name this variant constrains (e.g. "gender", "case").</summary>
    [XmlAttribute("type")]
    public string? DimensionType { get; set; }

    /// <summary>The value that must be active for this variant to apply (e.g. "feminin").</summary>
    [XmlAttribute("variant")]
    public string? VariantValue { get; set; }

    /// <summary>
    /// Comma-separated list of dimension values; alternative to <see cref="VariantValue"/>.
    /// One rule is emitted per value, all sharing the same body.
    /// Takes priority over <see cref="VariantValue"/> when both are present.
    /// </summary>
    [XmlAttribute("values")]
    public string? VariantValues { get; set; }

    /// <summary>Gets or sets the replacement rules applied when this variant is active.</summary>
    [XmlElement("Replacement")]
    public List<ReplacementType>? Replacements { get; set; }

    /// <summary>
    /// Nested sub-variants that inherit this variant's constraint and add further constraints.
    /// Used to express multi-dimension combinations without listing flat attribute permutations.
    /// </summary>
    [XmlElement("Variant")]
    public List<VariantType>? NestedVariants { get; set; }
}

/// <summary>
/// Holds the complete variant configuration for a language: the declared dimensions
/// and the list of variant rules.
/// </summary>
public class VariantsType
{
    /// <summary>Gets or sets the declared variant dimensions.</summary>
    [XmlElement("Dimension")]
    public List<VariantDimensionType>? Dimensions { get; set; }

    /// <summary>Gets or sets the list of variant rules.</summary>
    [XmlElement("Variant")]
    public List<VariantType>? Variants { get; set; }
}

/// <summary>
/// Configures how fractional values should be rendered.
/// </summary>
public class FractionType
{
    /// <summary>
    /// Gets or sets the number of digits considered by the fraction.
    /// </summary>
    [XmlAttribute("digits")]
    public int Digits { get; set; }

    /// <summary>
    /// Gets or sets the literal representation of the fraction.
    /// </summary>
    [XmlAttribute("string")]
    public string StringValue { get; set; } = null!;

    /// <summary>
    /// Optional comma-separated "dimension=value" pairs (e.g. "gender=feminin") forcing
    /// grammatical variant dimensions on the numerator fragment governed by this fraction term
    /// only. Parsed via <see cref="Utils.NumberToString.ForcedVariantSet.Parse"/>.
    /// </summary>
    [XmlAttribute("forceVariants")]
    public string? ForceVariants { get; set; }
}

/// <summary>
/// Represents a collection of fractional definitions.
/// </summary>
public class FractionListType
{
    /// <summary>
    /// Gets or sets the list of fraction mappings.
    /// </summary>
    [XmlElement("Fraction")]
    public List<FractionType> Fractions { get; set; } = null!;
}

/// <summary>
/// Gives the form of one pronounced decimal digit read digit by digit (e.g. German <c>eins</c>, where the level-1
/// composition text is <c>ein</c>).
/// </summary>
public class DecimalDigitType
{
    /// <summary>Gets or sets the digit, 0 to 9.</summary>
    [XmlAttribute("digit")]
    public int Digit { get; set; }

    /// <summary>Gets or sets the text read for the digit after the decimal separator.</summary>
    [XmlAttribute("string")]
    public string StringValue { get; set; } = null!;
}

/// <summary>
/// Represents the forms of the pronounced decimal digits that differ from the default (the language's zero for 0,
/// the standalone cardinal fragment for 1–9).
/// </summary>
public class DecimalDigitListType
{
    /// <summary>Gets or sets the digit forms.</summary>
    [XmlElement("DecimalDigit")]
    public List<DecimalDigitType> DecimalDigits { get; set; } = null!;
}

/// <summary>
/// Describes a single time unit (hour, minute, second) with its singular and plural forms.
/// </summary>
public class TimeUnitEntry
{
    /// <summary>Canonical unit name (e.g. "hour", "minute", "second").</summary>
    [XmlAttribute("name")]
    public string Name { get; set; } = "";

    /// <summary>Singular form of the unit (e.g. "heure").</summary>
    [XmlAttribute("singular")]
    public string Singular { get; set; } = "";

    /// <summary>Plural form of the unit (e.g. "heures").</summary>
    [XmlAttribute("plural")]
    public string Plural { get; set; } = "";

    /// <summary>
    /// Optional numeral form to use when count == 1, overriding the standard Convert(1) result.
    /// Useful when the unit has a grammatical gender that requires a different form of "one"
    /// (e.g. <c>count1form="eine"</c> for German feminine nouns like "Stunde").
    /// </summary>
    [XmlAttribute("count1form")]
    public string? Count1Form { get; set; }

    /// <summary>
    /// Optional comma-separated "dimension=value" pairs (e.g. "gender=feminin") forcing
    /// grammatical variant dimensions on the numeral fragment of this unit only, on top of the
    /// language's declared dimension defaults and any caller-supplied variant. Caller variants for
    /// other dimensions remain active. Parsed via <see cref="Utils.NumberToString.ForcedVariantSet.Parse"/>.
    /// </summary>
    [XmlAttribute("forceVariants")]
    public string? ForceVariants { get; set; }

    /// <summary>
    /// Optional lexical-form-selector type name or built-in alias (currently only <c>"default"</c>),
    /// for a selector that needs no selector-specific configuration. Choosing which named
    /// <see cref="Forms"/> entry applies to a given count/context. Resolved once, via reflection,
    /// while loading configuration — never on the conversion hot path. When both this attribute
    /// and <see cref="LexicalFormSelector"/> are omitted, the built-in default selector is used
    /// (count 1 → "singular", otherwise "plural"), which is exactly today's Singular/Plural
    /// behavior. Ignored when <see cref="LexicalFormSelector"/> is present.
    /// </summary>
    [XmlAttribute("formSelector")]
    public string? FormSelector { get; set; }

    /// <summary>
    /// Optional structured selector declaration, used instead of <see cref="FormSelector"/> when
    /// the selector needs its own configuration subtree. See
    /// <see cref="Utils.NumberToString.LexicalFormSelectorConfiguration"/>.
    /// </summary>
    [XmlElement("LexicalFormSelector")]
    public LexicalFormSelectorElementType? LexicalFormSelector { get; set; }

    /// <summary>
    /// Optional named lexical forms for this unit (e.g. an "attributive" form), beyond the
    /// "singular"/"plural" forms implicitly synthesized from <see cref="Singular"/>/<see cref="Plural"/>.
    /// Entries here override the synthesized "singular"/"plural" keys if reused, and add any other
    /// key a configured selector may request.
    /// </summary>
    [XmlElement("Forms")]
    public LexicalFormsType? Forms { get; set; }
}

/// <summary>
/// Declares a custom lexical-form-selector type together with its own, selector-owned
/// configuration subtree. Used instead of the plain <c>formSelector</c> attribute when the
/// selector needs configuration beyond its type name.
/// </summary>
public class LexicalFormSelectorElementType
{
    /// <summary>The selector type name or built-in alias (same vocabulary as <see cref="TimeUnitEntry.FormSelector"/>).</summary>
    [XmlAttribute("type")]
    public string Type { get; set; } = "";

    /// <summary>
    /// The raw <c>&lt;Configuration&gt;</c> element, interpreted entirely by the selector — the
    /// core library never reads its content. <see langword="null"/> when the selector needs no
    /// configuration (a plain <c>&lt;LexicalFormSelector type="..."/&gt;</c> with no children).
    /// </summary>
    [XmlAnyElement]
    public XmlElement? Configuration { get; set; }
}

/// <summary>
/// Holds time-unit configuration for a language (hours, minutes, seconds).
/// </summary>
public class TimeUnitsType
{
    /// <summary>Gets or sets the list of time unit definitions.</summary>
    [XmlElement("Unit")]
    public List<TimeUnitEntry>? Units { get; set; }

    /// <summary>Gets or sets the list of per-hour word replacements (e.g. "midnight", "noon").</summary>
    [XmlElement("SpecialHour")]
    public List<SpecialHourEntry>? SpecialHours { get; set; }
}

/// <summary>
/// Declares a literal word or phrase replacing the numeral hour fragment for one specific hour
/// of the day when rendering Convert(TimeOnly)/Convert(DateTime) (e.g. "midnight" for hour 0,
/// "noon" for hour 12).
/// </summary>
public class SpecialHourEntry
{
    /// <summary>The 24-hour clock hour (0-23) this rule applies to.</summary>
    [XmlAttribute("hour")]
    public int Hour { get; set; }

    /// <summary>The literal word or phrase replacing the hour fragment (e.g. "midnight").</summary>
    [XmlAttribute("value")]
    public string Value { get; set; } = "";

    /// <summary>
    /// When <see langword="false"/> (default), the rule applies only when minute and second are
    /// both zero (sub-second precision is ignored, e.g. 12:00:00.500 still counts). When
    /// <see langword="true"/>, it applies for the entire hour (e.g. 12:00:00 through
    /// 12:59:59...); non-zero minutes/seconds are still appended after <see cref="Value"/> as
    /// usual.
    /// </summary>
    [XmlAttribute("wholeHour")]
    public bool WholeHour { get; set; }
}

/// <summary>XML representation of idiomatic clock-time rules.</summary>
public class ClockTimeType
{
    /// <summary>Gets or sets the rounding step in minutes.</summary>
    [XmlAttribute("step")]
    public int Step { get; set; }

    /// <summary>Gets or sets the numeric hour cycle, either 12 or 24.</summary>
    [XmlAttribute("hourCycle")]
    public int HourCycle { get; set; } = 24;

    /// <summary>Gets or sets the configured clock-position rules.</summary>
    [XmlElement("Rule")]
    public List<ClockTimeRuleEntry>? Rules { get; set; }
}

/// <summary>XML representation of one idiomatic clock-position rule.</summary>
public class ClockTimeRuleEntry
{
    /// <summary>Gets or sets the native <see cref="IntRange{T}"/> minute range expression.</summary>
    [XmlAttribute("range")]
    public string Range { get; set; } = "";

    /// <summary>Gets or sets the optional projected display-hour range expression.</summary>
    [XmlAttribute("displayHourRange")]
    public string? DisplayHourRange { get; set; }

    /// <summary>Gets or sets the reference-hour offset.</summary>
    [XmlAttribute("hourOffset")]
    public int HourOffset { get; set; }

    /// <summary>Gets or sets the configured hour rendering form.</summary>
    [XmlAttribute("hourForm")]
    public ClockHourForm HourForm { get; set; }

    /// <summary>Gets or sets variants forced while rendering the hour placeholder.</summary>
    [XmlAttribute("hourForceVariants")]
    public string? HourForceVariants { get; set; }

    /// <summary>Gets or sets variants forced while rendering the amount placeholder.</summary>
    [XmlAttribute("amountForceVariants")]
    public string? AmountForceVariants { get; set; }

    /// <summary>Gets or sets the phrase pattern.</summary>
    [XmlAttribute("pattern")]
    public string Pattern { get; set; } = "";

    /// <summary>Gets or sets the optional phrase pattern used after special-hour replacement.</summary>
    [XmlAttribute("specialHourPattern")]
    public string? SpecialHourPattern { get; set; }

    /// <summary>Gets or sets the optional minute amount reference.</summary>
    [XmlAttribute("amountReference")]
    public int AmountReference { get; set; }

    /// <summary>Gets whether <see cref="AmountReference"/> was supplied.</summary>
    [XmlIgnore]
    public bool AmountReferenceSpecified { get; set; }

    /// <summary>Gets or sets the optional amount direction.</summary>
    [XmlAttribute("amountDirection")]
    public ClockAmountDirection AmountDirection { get; set; }

    /// <summary>Gets whether <see cref="AmountDirection"/> was supplied.</summary>
    [XmlIgnore]
    public bool AmountDirectionSpecified { get; set; }
}

/// <summary>
/// XML element <c>&lt;ScaleForm scale="…"&gt;</c> inside <c>&lt;NumberScale&gt;</c>: declares the named
/// lexical forms of one scale noun (e.g. the Arabic dual/plural/accusative forms of "thousand") and
/// the selector choosing which form the group multiplier governs. Projected into
/// <c>NumberToStringConverterOptions.ScaleForms</c> and <c>ScaleFormSelectors</c>.
/// </summary>
public class ScaleFormEntry
{
    /// <summary>The scale index the forms apply to (1 = thousands, 2 = millions, …).</summary>
    [XmlAttribute("scale")]
    public int Scale { get; set; }

    /// <summary>Optional selector type name or built-in alias (same vocabulary as <see cref="TimeUnitEntry.FormSelector"/>).</summary>
    [XmlAttribute("formSelector")]
    public string? FormSelector { get; set; }

    /// <summary>Optional structured selector declaration, used instead of <see cref="FormSelector"/> when the selector needs its own configuration.</summary>
    [XmlElement("LexicalFormSelector")]
    public LexicalFormSelectorElementType? LexicalFormSelector { get; set; }

    /// <summary>
    /// Optional junction between the group multiplier and this scale noun, overriding the NumberScale default
    /// whichever form is selected; <see langword="null"/> when absent. An empty string is kept (Finnish
    /// <c>kaksituhatta</c>). Projected into <c>NumberToStringConverterOptions.ScaleFormMultiplierSeparators</c>.
    /// </summary>
    [XmlAttribute("multiplierSeparator")]
    public string? MultiplierSeparator { get; set; }

    /// <summary>
    /// Optional named forms, overriding or extending the "singular"/"plural" forms synthesized from
    /// the scale name. Each form may force variants on the multiplier it governs
    /// (<see cref="LexicalFormEntry.ForceVariants"/>).
    /// </summary>
    [XmlElement("Forms")]
    public LexicalFormsType? Forms { get; set; }
}

/// <summary>
/// XML element <c>&lt;GeneratedScaleForm suffix="…"&gt;</c> inside <c>&lt;NumberScale&gt;</c>: declares the
/// suffix fragments of every scale noun the NumberScale generates with one suffix (one index of
/// <c>&lt;Suffixes&gt;</c>), the selector choosing the fragment from the group multiplier, and the
/// variants each fragment may force on that multiplier. Projected into
/// <c>NumberToStringConverterOptions.GeneratedScaleForms</c>.
/// </summary>
public class GeneratedScaleFormEntry
{
    /// <summary>The index of the suffix in <c>&lt;Suffixes&gt;</c> (0 = first suffix).</summary>
    [XmlAttribute("suffix")]
    public int Suffix { get; set; }

    /// <summary>Optional selector type name or built-in alias (same vocabulary as <see cref="ScaleFormEntry.FormSelector"/>).</summary>
    [XmlAttribute("formSelector")]
    public string? FormSelector { get; set; }

    /// <summary>Optional structured selector declaration, used instead of <see cref="FormSelector"/> when the selector needs its own configuration.</summary>
    [XmlElement("LexicalFormSelector")]
    public LexicalFormSelectorElementType? LexicalFormSelector { get; set; }

    /// <summary>The suffix fragment of each form key.</summary>
    [XmlElement("Forms")]
    public GeneratedScaleFormsType? Forms { get; set; }
}

/// <summary>Holds the suffix fragments of a <see cref="GeneratedScaleFormEntry"/>.</summary>
public class GeneratedScaleFormsType
{
    /// <summary>Gets or sets the form entries.</summary>
    [XmlElement("Form")]
    public List<GeneratedScaleFormValueEntry>? Entries { get; set; }
}

/// <summary>
/// Maps one form key of a generated scale family to its suffix fragment and to the variants it forces
/// on the multiplier when selected.
/// </summary>
public class GeneratedScaleFormValueEntry
{
    /// <summary>The form key, looked up by the configured <see cref="Utils.NumberToString.ILexicalFormSelector"/>.</summary>
    [XmlAttribute("key")]
    public string Key { get; set; } = "";

    /// <summary>The suffix fragment joined to the Conway prefix (e.g. "она" for триллиона).</summary>
    [XmlAttribute("value")]
    public string Value { get; set; } = "";

    /// <summary>Optional comma-separated <c>dimension=value</c> variants forced on the multiplier of this form.</summary>
    [XmlAttribute("forceVariants")]
    public string? ForceVariants { get; set; }
}

/// <summary>
/// Holds named lexical form entries for a configurable constituent (e.g. a time unit).
/// </summary>
public class LexicalFormsType
{
    /// <summary>Gets or sets the named form entries.</summary>
    [XmlElement("Form")]
    public List<LexicalFormEntry>? Entries { get; set; }
}

/// <summary>
/// Maps one lexical form key (e.g. "singular", "attributive", "few") to its localized word.
/// </summary>
public class LexicalFormEntry
{
    /// <summary>The form key, looked up by a configured <see cref="Utils.NumberToString.ILexicalFormSelector"/>.</summary>
    [XmlAttribute("key")]
    public string Key { get; set; } = "";

    /// <summary>The localized word for this form.</summary>
    [XmlAttribute("value")]
    public string Value { get; set; } = "";

    /// <summary>
    /// Optional comma-separated <c>dimension=value</c> variants that this form forces on the multiplier it governs, when
    /// it is selected. Only meaningful on the forms of a <see cref="ScaleFormEntry"/> (Spanish <c>millón</c> /
    /// <c>millones</c>: <c>gender=masculino</c>), projected into
    /// <c>NumberToStringConverterOptions.ScaleFormMultiplierForcedVariants</c>; the variants apply to the multiplier,
    /// not to the scale noun itself. The schema rejects it on other forms, and so does the loader for a time unit.
    /// </summary>
    [XmlAttribute("forceVariants")]
    public string? ForceVariants { get; set; }
}

/// <summary>
/// Holds the currency-phrase configuration of a language, used by <c>ConvertCurrency</c>.
/// </summary>
public class CurrencyType
{
    /// <summary>
    /// Comma-separated <c>dimension=value</c> pairs forced on the numeral of every currency amount (unit and subunit),
    /// which governs the currency noun, e.g. <c>"form=attributive"</c> for Spanish (un euro, veintiún euros). The
    /// variants of a <c>CurrencyDefinition</c> (its gender, for instance) take precedence over them, and they take
    /// precedence over the caller's variants. Absent: nothing is forced.
    /// </summary>
    [XmlAttribute("forceVariants")]
    public string? ForceVariants { get; set; }

    /// <summary>
    /// Legacy shorthand (NTS-51) for a <see cref="NounConnector"/> with a single substitution on
    /// <see cref="TerminalScales"/>: text placed between the numeral and the currency noun when the numeral ends on the
    /// noun of a covered scale, e.g. <c>"de"</c>: <c>un millón de euros</c>, but <c>un millón doscientos mil euros</c>.
    /// Cannot be combined with <see cref="NounConnector"/>. Absent: none.
    /// </summary>
    [XmlAttribute("terminalScaleConnector")]
    public string? TerminalScaleConnector { get; set; }

    /// <summary>
    /// The scale indices (range syntax, e.g. <c>"2.."</c>) whose noun, ending the numeral, takes the legacy
    /// <see cref="TerminalScaleConnector"/>. Required with it, forbidden without it.
    /// </summary>
    [XmlAttribute("terminalScales")]
    public string? TerminalScales { get; set; }

    /// <summary>
    /// The connector between the numeral of a currency amount and its noun (NTS-52): a default and contextual
    /// substitutions. Absent: no connector.
    /// </summary>
    [XmlElement("NounConnector")]
    public CurrencyNounConnectorType? NounConnector { get; set; }

    /// <summary>
    /// Replacements applied to the rendered numeral of a currency amount before the noun (NTS-51), e.g. Italian
    /// <c>uno</c> → <c>un</c> except before the nouns taking the article <c>lo</c>.
    /// </summary>
    [XmlElement("Replacement")]
    public List<CurrencyReplacementType>? Replacements { get; set; }
}

/// <summary>
/// A replacement applied to the numeral of a currency amount (see <see cref="CurrencyType.Replacements"/>): the
/// <see cref="ReplacementType"/> attributes, without <c>onScale</c>, <c>onValue</c> or variant children, plus an
/// optional condition on the currency noun.
/// </summary>
public class CurrencyReplacementType : ReplacementType
{
    /// <summary>
    /// Comma-separated beginnings of the currency noun (ignoring case) before which the replacement does not apply,
    /// e.g. <c>"z,gn,ps,x,y,sb,sc"</c> for Italian (<c>uno zloty</c>, <c>uno scellino</c>). Absent: always applies.
    /// </summary>
    [XmlAttribute("exceptBeforeNoun")]
    public string? ExceptBeforeNoun { get; set; }
}

/// <summary>
/// XML element <c>&lt;NounConnector&gt;</c> of <c>&lt;Currency&gt;</c> (NTS-52): the connector between the numeral of a
/// currency amount and its noun, as a default and the <c>&lt;Substitution&gt;</c> children that differ from it.
/// </summary>
public class CurrencyNounConnectorType
{
    /// <summary>The connector applying when no substitution matches. Absent or empty: none.</summary>
    [XmlAttribute("default")]
    public string? Default { get; set; }

    /// <summary>
    /// The text between the default connector and the noun. Absent: the language's separator.
    /// </summary>
    [XmlAttribute("nounSeparator")]
    public string? NounSeparator { get; set; }

    /// <summary>The contextual substitutions, in declaration order (authoritative at equal specificity).</summary>
    [XmlElement("Substitution")]
    public List<CurrencyNounConnectorSubstitutionType>? Substitutions { get; set; }
}

/// <summary>
/// XML element <c>&lt;Substitution&gt;</c> of <c>&lt;NounConnector&gt;</c> (NTS-52): a connector applying when every
/// declared constraint holds; at least one of <see cref="TerminalScales"/>, <see cref="NumberRange"/> and
/// <see cref="BeforeNoun"/> is required.
/// </summary>
public class CurrencyNounConnectorSubstitutionType
{
    /// <summary>The connector (empty for none), e.g. <c>"de"</c>, <c>"d'"</c>.</summary>
    [XmlAttribute("value")]
    public string Value { get; set; } = "";

    /// <summary>The text between the connector and the noun, e.g. <c>""</c> after <c>d'</c>. Absent: the language's separator.</summary>
    [XmlAttribute("nounSeparator")]
    public string? NounSeparator { get; set; }

    /// <summary>The scale indices (range syntax, at least 1, e.g. <c>"2.."</c>) the numeral must end on. Absent: no condition.</summary>
    [XmlAttribute("terminalScales")]
    public string? TerminalScales { get; set; }

    /// <summary>The counts (range syntax, e.g. <c>"20.."</c>) of the amount. Absent: no condition.</summary>
    [XmlAttribute("numberRange")]
    public string? NumberRange { get; set; }

    /// <summary>
    /// When positive, <see cref="NumberRange"/> is tested against the count modulo this value (e.g. 100: its last two
    /// digits). 0 (absent): the count itself.
    /// </summary>
    [XmlAttribute("numberModulo")]
    public long NumberModulo { get; set; }

    /// <summary>
    /// Tells <see cref="XmlSerializer"/> to write <c>numberModulo</c> only when it is set: the XSD declares an integer of
    /// at least 2, so the default 0 is left out.
    /// </summary>
    /// <returns><see langword="true"/> when <see cref="NumberModulo"/> is not 0.</returns>
    [EditorBrowsable(EditorBrowsableState.Never)]
    public bool ShouldSerializeNumberModulo() => NumberModulo != 0;

    /// <summary>
    /// Comma-separated beginnings of the currency noun (compared ignoring case), one of which must begin it, e.g.
    /// <c>"a,e,i,o,u"</c>. Absent: no condition.
    /// </summary>
    [XmlAttribute("beforeNoun")]
    public string? BeforeNoun { get; set; }
}

/// <summary>
/// XML element <c>&lt;ScaleConnector&gt;</c> of <c>&lt;Language&gt;</c> (NTS-53): the connector between the multiplier
/// of a scale group and its scale noun, as a default and the <c>&lt;Substitution&gt;</c> children that differ from it.
/// It refines the legacy <c>scaleConnector</c>/<c>scaleConnectorThreshold</c> attributes, which act as its last
/// declared substitution.
/// </summary>
public class ScaleConnectorType
{
    /// <summary>The connector applying when nothing else matches. Absent or empty: none.</summary>
    [XmlAttribute("default")]
    public string? Default { get; set; }

    /// <summary>The contextual substitutions, in declaration order (authoritative at equal specificity).</summary>
    [XmlElement("Substitution")]
    public List<ScaleConnectorSubstitutionType>? Substitutions { get; set; }
}

/// <summary>
/// XML element <c>&lt;Substitution&gt;</c> of <c>&lt;ScaleConnector&gt;</c> (NTS-53): a connector applying when every
/// declared constraint holds; at least one of <see cref="NumberRange"/> and <see cref="Scales"/> is required.
/// </summary>
public class ScaleConnectorSubstitutionType
{
    /// <summary>The connector (empty for none), e.g. <c>"de"</c>.</summary>
    [XmlAttribute("value")]
    public string Value { get; set; } = "";

    /// <summary>
    /// The values (range syntax, e.g. <c>"20.."</c>) of the whole multiplier of the group, a paired multiplier included.
    /// Absent: no condition.
    /// </summary>
    [XmlAttribute("numberRange")]
    public string? NumberRange { get; set; }

    /// <summary>
    /// When positive, <see cref="NumberRange"/> is tested against the multiplier modulo this value (e.g. 100: its last
    /// two digits). 0 (absent): the multiplier itself.
    /// </summary>
    [XmlAttribute("numberModulo")]
    public long NumberModulo { get; set; }

    /// <summary>
    /// Tells <see cref="XmlSerializer"/> to write <c>numberModulo</c> only when it is set: the XSD declares an integer of
    /// at least 2, so the default 0 is left out.
    /// </summary>
    /// <returns><see langword="true"/> when <see cref="NumberModulo"/> is not 0.</returns>
    [EditorBrowsable(EditorBrowsableState.Never)]
    public bool ShouldSerializeNumberModulo() => NumberModulo != 0;

    /// <summary>The scale indices (range syntax, at least 1, e.g. <c>"2.."</c>) of the group. Absent: no condition.</summary>
    [XmlAttribute("scales")]
    public string? Scales { get; set; }
}

/// <summary>
/// Holds date-format configuration for a language.
/// </summary>
public class DateFormatType
{
    /// <summary>
    /// Pattern for rendering a date. Supported tokens: {month}, {ordinal-day}, {cardinal-day}, {year}.
    /// Example: "{month} {ordinal-day}, {year}" → "July second, twenty twenty-six".
    /// </summary>
    [XmlAttribute("pattern")]
    public string Pattern { get; set; } = "";

    /// <summary>Special string for day 1 in {ordinal-day} (e.g. "first" override).</summary>
    [XmlAttribute("firstDay")]
    public string? FirstDay { get; set; }

    /// <summary>Special string for day 1 in {cardinal-day} (e.g. "premier" in French, "ersten" in German).</summary>
    [XmlAttribute("firstCardinalDay")]
    public string? FirstCardinalDay { get; set; }

    /// <summary>Connector between the date and the time when converting a DateTime.</summary>
    [XmlAttribute("dateTimeConnector")]
    public string? DateTimeConnector { get; set; }
}

/// <summary>
/// Holds multiplicative configuration for a language (e.g. 1 → "once", 2 → "twice").
/// </summary>
public class MultiplicativesType
{
    /// <summary>Suffix appended to the cardinal for unnamed multiplicatives (e.g. " times").</summary>
    [XmlAttribute("suffix")]
    public string? Suffix { get; set; }

    /// <summary>Named multiplicative entries.</summary>
    [XmlElement("Multiplicative")]
    public List<MultiplicativeEntryType>? Entries { get; set; }
}

/// <summary>
/// Maps a specific multiplier value to its named multiplicative form.
/// </summary>
public class MultiplicativeEntryType
{
    /// <summary>The multiplier value.</summary>
    [XmlAttribute("value")]
    public int Value { get; set; }

    /// <summary>The multiplicative string for this value.</summary>
    [XmlAttribute("string")]
    public string String { get; set; } = "";
}

/// <summary>
/// Describes the conversion settings for a single language or culture.
/// </summary>
public class LanguageType
{
    /// <summary>
    /// Gets or sets the list of culture names served by the configuration.
    /// </summary>
    [XmlElement("Culture")]
    public List<string> Cultures { get; set; } = null!;

    /// <summary>
    /// Gets or sets the base culture identifier to inherit defaults from.
    /// </summary>
    [XmlAttribute("baseOn")]
    public string BaseOn { get; set; } = null!;

    /// <summary>
    /// Gets or sets the number of digits grouped together when formatting.
    /// </summary>
    [XmlAttribute("groupSize")]
    public int GroupSize { get; set; }

    /// <summary>
    /// Gets or sets the optional group pattern: the digit widths of the successive groups from the units
    /// upward, comma-separated, the last width repeating (e.g. <c>"3,2"</c> for the Indian grouping
    /// 12,34,56,789). <see langword="null"/> means every group has the width of the digit tables.
    /// </summary>
    [XmlAttribute("groupPattern")]
    public string? GroupPattern { get; set; }

    /// <summary>
    /// Gets or sets the separator used between groups.
    /// </summary>
    [XmlAttribute("separator")]
    public string Separator { get; set; } = null!;

    /// <summary>
    /// Gets or sets the textual separator used between digit groups.
    /// </summary>
    [XmlAttribute("groupSeparator")]
    public string GroupSeparator { get; set; } = null!;

    /// <summary>
    /// Gets or sets the literal used to represent zero.
    /// </summary>
    [XmlAttribute("zero")]
    public string Zero { get; set; } = null!;

    /// <summary>
    /// Gets or sets the literal prefix applied to negative numbers.
    /// </summary>
    [XmlAttribute("minus")]
    public string Minus { get; set; } = null!;

    /// <summary>
    /// Gets or sets the string inserted before fractional parts.
    /// </summary>
    [XmlAttribute("decimalSeparator")]
    public string DecimalSeparator { get; set; } = null!;

    /// <summary>
    /// Gets or sets the connector used when pronouncing fractions (e.g., "sur").
    /// </summary>
    [XmlAttribute("fractionSeparator")]
    public string FractionSeparator { get; set; } = null!;

    /// <summary>
    /// Gets or sets the maximum supported number as a string representation.
    /// </summary>
    [XmlAttribute("maxNumber")]
    public string MaxNumber { get; set; } = null!;

    /// <summary>
    /// Gets or sets the largest number of decimal digits that <c>LanguageDefault</c> may read digit by digit when no
    /// fraction is configured for that count (a non-negative integer as a string; <c>0</c> disables the automatic
    /// fallback). <see langword="null"/> when absent: unlimited, or inherited through <c>baseOn</c>.
    /// </summary>
    [XmlAttribute("decimalDigitByDigitMaxDigits")]
    public string DecimalDigitByDigitMaxDigits { get; set; } = null!;

    /// <summary>
    /// Gets or sets the connector joining a non-zero integer part to a named decimal fraction in
    /// <c>MathematicalFraction</c> mode (e.g. "et": <c>deux et quatre dixièmes</c>). <see langword="null"/> when absent:
    /// that mode then supports a zero integer part only.
    /// </summary>
    [XmlAttribute("mixedFractionSeparator")]
    public string MixedFractionSeparator { get; set; } = null!;

    /// <summary>
    /// Gets or sets the group definitions used when splitting large numbers (the default tables,
    /// declared by the <c>&lt;Groups&gt;</c> element without <c>onScale</c>).
    /// </summary>
    [XmlElement(ElementName = "Groups")]
    public GroupsListType Groups { get; set; } = null!;

    /// <summary>
    /// Gets or sets the tables declared by <c>&lt;Groups onScale="…"&gt;</c> elements, rendering the
    /// multiplier of the covered scales (see <see cref="Utils.NumberToString.ScaleScopedGroups"/>).
    /// </summary>
    [XmlIgnore]
    public List<GroupsListType>? ScaleScopedGroups { get; set; }

    /// <summary>
    /// Gets or sets the <c>multiplierPosition</c> attribute: <c>beforeScale</c> (default, "two thousand")
    /// or <c>afterScale</c> (the scale noun first, e.g. Ewe <c>akpe eve</c>).
    /// </summary>
    [XmlAttribute("multiplierPosition")]
    public string? MultiplierPosition { get; set; }

    /// <summary>
    /// Gets or sets the special-case number mappings for the language.
    /// </summary>
    [XmlElement(ElementName = "Exceptions")]
    public NumberListType Exceptions { get; set; } = null!;

    /// <summary>
    /// Gets or sets the scale definition for large numbers.
    /// </summary>
    [XmlElement(ElementName = "NumberScale")]
    public NumberScaleType NumberScale { get; set; } = null!;

    /// <summary>
    /// Gets or sets the post-processing replacement rules.
    /// </summary>
    [XmlElement(ElementName = "Replacements")]
    public ReplacementsListType Replacements { get; set; } = null!;

    /// <summary>
    /// Gets or sets the optional language-specific finalizer type name.
    /// The value can be either the full type name or the short type name.
    /// </summary>
    [XmlElement(ElementName = "LanguageSpecifics")]
    public string LanguageSpecificsTypeName { get; set; } = null!;

    /// <summary>
    /// Gets or sets the fraction configuration applied to decimal values.
    /// </summary>
    [XmlElement(ElementName = "Fractions")]
    public FractionListType Fractions { get; set; } = null!;

    /// <summary>
    /// Gets or sets the forms of the pronounced decimal digits that differ from the default (NTS-30A).
    /// </summary>
    [XmlElement(ElementName = "DecimalDigits")]
    public DecimalDigitListType DecimalDigits { get; set; } = null!;

    /// <summary>
    /// Gets or sets the ordinal configuration for this language.
    /// </summary>
    [XmlElement(ElementName = "Ordinals")]
    public OrdinalsType Ordinals { get; set; } = null!;

    /// <summary>
    /// Gets or sets the morphological variant configuration for this language.
    /// Declares the available dimensions and the replacement rules for each combination.
    /// </summary>
    [XmlElement(ElementName = "Variants")]
    public VariantsType Variants { get; set; } = null!;

    /// <summary>
    /// Gets or sets the year-format configuration used by <see cref="NumberToStringConverter.ConvertYear(int)"/>.
    /// When absent, <c>ConvertYear</c> falls back to <c>Convert</c>.
    /// </summary>
    [XmlElement(ElementName = "YearFormat")]
    public YearFormatType? YearFormat { get; set; }

    /// <summary>
    /// Gets or sets the trigger rules applied at specific points in the conversion pipeline.
    /// Multiple Trigger elements are processed in declaration order.
    /// </summary>
    [XmlElement(ElementName = "Trigger")]
    public List<TriggerType>? Triggers { get; set; }

    /// <summary>
    /// Gets or sets the multiplicative configuration (e.g. 1 → "once", 2 → "twice").
    /// </summary>
    [XmlElement(ElementName = "Multiplicatives")]
    public MultiplicativesType? Multiplicatives { get; set; }

    /// <summary>Gets or sets the word inserted between scale groups when the lower group is small.</summary>
    [XmlAttribute("groupConnector")]
    public string? GroupConnector { get; set; }

    /// <summary>Gets or sets the threshold (as string) below which the group connector is used.</summary>
    [XmlAttribute("groupConnectorThreshold")]
    public string? GroupConnectorThresholdString { get; set; }

    /// <summary>Gets the threshold below which <see cref="GroupConnector"/> is used instead of the regular group separator.</summary>
    [XmlIgnore]
    public int GroupConnectorThreshold =>
        int.TryParse(GroupConnectorThresholdString, out var n) ? n : 100;

    /// <summary>
    /// Gets or sets the word inserted inside a group between hundreds and the lower part
    /// when the lower part is below <see cref="IntraGroupConnectorThreshold"/>.
    /// Example: "linh" for Vietnamese (101 → "một trăm linh một").
    /// </summary>
    [XmlAttribute("intraGroupConnector")]
    public string? IntraGroupConnector { get; set; }

    /// <summary>Gets or sets the threshold (as string) below which the intra-group connector is inserted.</summary>
    [XmlAttribute("intraGroupConnectorThreshold")]
    public string? IntraGroupConnectorThresholdString { get; set; }

    /// <summary>Gets the threshold below which <see cref="IntraGroupConnector"/> is inserted.</summary>
    [XmlIgnore]
    public int IntraGroupConnectorThreshold =>
        int.TryParse(IntraGroupConnectorThresholdString, out var n) ? n : 10;

    /// <summary>
    /// Gets or sets the connector word inserted between a group's digit text and the scale name
    /// when the group's numeric value is at or above <see cref="ScaleConnectorThreshold"/>.
    /// Example: "de" for Romanian (douăzeci de mii = 20 000).
    /// </summary>
    [XmlAttribute("scaleConnector")]
    public string? ScaleConnector { get; set; }

    /// <summary>Gets or sets the threshold (as string) at or above which <see cref="ScaleConnector"/> is inserted.</summary>
    [XmlAttribute("scaleConnectorThreshold")]
    public string? ScaleConnectorThresholdString { get; set; }

    /// <summary>Gets the threshold at or above which <see cref="ScaleConnector"/> is inserted between a multiplier and the scale name.</summary>
    [XmlIgnore]
    public int ScaleConnectorThreshold =>
        int.TryParse(ScaleConnectorThresholdString, out var n) ? n : 20;

    /// <summary>
    /// Gets or sets the contextual scale connector (NTS-53), refining <see cref="ScaleConnector"/>: a default and
    /// substitutions on the multiplier (optionally modulo) and the scale. <see langword="null"/> when absent: inherited
    /// through <c>baseOn</c>, otherwise only the <see cref="ScaleConnector"/> shorthand.
    /// </summary>
    [XmlElement(ElementName = "ScaleConnector")]
    public ScaleConnectorType? ScaleConnectorRules { get; set; }

    /// <summary>
    /// Gets or sets the connector placed before the last additive component of every numeral phrase: the last
    /// non-zero position of a group, or the last non-zero group of the whole number when it is a single component.
    /// Example: "и" for Bulgarian (двадесет и едно, сто двадесет и едно, хиляда и сто). <see langword="null"/> when
    /// absent: inherited through <c>baseOn</c>, otherwise no connector; an explicit empty value removes it.
    /// </summary>
    [XmlAttribute("finalComponentConnector")]
    public string? FinalComponentConnector { get; set; }

    /// <summary>
    /// Gets or sets the connector placed between groups only, at the junction before the last non-zero group of every
    /// numeral phrase, without affecting the composition inside a group. Example: "eta" for Basque (hirurogei milioi
    /// berrehun mila eta bat, bi milioi eta zazpiehun mila). <see langword="null"/> when absent: inherited through
    /// <c>baseOn</c>, otherwise no connector; an explicit empty value removes it.
    /// </summary>
    [XmlAttribute("finalGroupConnector")]
    public string? FinalGroupConnector { get; set; }

    /// <summary>
    /// Gets or sets the multiplier text of a whole zero group read between a higher and a lower non-zero group: the
    /// group is then rendered as this text followed by its scale noun. Example: "không" for Vietnamese (năm mươi triệu
    /// không nghìn một trăm linh hai, 50 000 102). <see langword="null"/> when absent: inherited through
    /// <c>baseOn</c>, otherwise such groups are skipped; an explicit empty value removes it.
    /// </summary>
    [XmlAttribute("internalZeroGroupString")]
    public string? InternalZeroGroupString { get; set; }

    /// <summary>
    /// Gets or sets the currency-phrase configuration (the variants of a numeral governing a currency noun).
    /// <see langword="null"/> when absent: inherited through <c>baseOn</c>, otherwise none.
    /// </summary>
    [XmlElement(ElementName = "Currency")]
    public CurrencyType? Currency { get; set; }

    /// <summary>Gets or sets the time-unit configuration (hours, minutes, seconds).</summary>
    [XmlElement(ElementName = "TimeUnits")]
    public TimeUnitsType? TimeUnits { get; set; }

    /// <summary>Gets or sets idiomatic clock-time formatting.</summary>
    [XmlElement(ElementName = "ClockTime")]
    public ClockTimeType? ClockTime { get; set; }

    /// <summary>Gets or sets the date-format configuration.</summary>
    [XmlElement(ElementName = "DateFormat")]
    public DateFormatType? DateFormat { get; set; }
}

/// <summary>
/// A text-replacement rule inside a <see cref="TriggerType"/>.
/// Selects the most specific matching variant form, or <see cref="To"/> as the unconditional default.
/// Uses the same <see cref="FormVariantType"/> nesting as <c>Replacement</c>, <c>Ordinal</c>, and
/// <c>OrdinalException</c>: leaf nodes provide positional <c>forms</c> or a single <c>value</c>;
/// intermediate nodes add dimension constraints via <c>type</c>+<c>variant</c>.
/// </summary>
public class TriggerReplaceType
{
    /// <summary>Gets or sets the text or regex pattern to match.</summary>
    [XmlAttribute("from")]
    public string From { get; set; } = null!;

    /// <summary>
    /// Gets or sets the unconditional default replacement.
    /// When omitted, no replacement occurs if no conditional form matches.
    /// May contain backreferences ($1, ${name}) when <see cref="IsRegex"/> is true.
    /// </summary>
    [XmlAttribute("to")]
    public string? To { get; set; }

    /// <summary>
    /// Gets or sets whether <see cref="From"/> is treated as a .NET regular expression.
    /// Defaults to <see langword="false"/> (literal string match).
    /// </summary>
    [XmlAttribute("regex")]
    public bool IsRegex { get; set; }

    /// <summary>
    /// Per-dimension-value form declarations expanded at load time.
    /// The most specific matching form is selected at runtime.
    /// </summary>
    [XmlElement("Variant")]
    public List<FormVariantType>? FormVariants { get; set; }
}

/// <summary>
/// A trigger that fires at a specific point in the conversion pipeline and applies
/// text replacements, each optionally selecting a form based on active variant values.
/// </summary>
public class TriggerType
{
    /// <summary>
    /// Gets or sets when the trigger fires.
    /// Syntax: "group", "group(N)", "group(N,M)", "groupWithScale", "groupWithScale(N)", "end".
    /// Group indices: 0=units, 1=thousands, 2=millions, … (negative values reserved for decimals).
    /// </summary>
    [XmlAttribute("executeAt")]
    public string ExecuteAt { get; set; } = null!;

    /// <summary>
    /// Gets or sets the replacement rules applied when this trigger fires.
    /// Each Replace is applied independently; for each one the most specific matching
    /// variant form is selected and applied exactly once.
    /// </summary>
    [XmlElement("Replace")]
    public List<TriggerReplaceType>? Replaces { get; set; }
}

/// <summary>
/// Describes a range of years for which the split-at-hundreds algorithm applies in <see cref="YearFormatType"/>.
/// </summary>
public class YearFormatSplitRangeType
{
    /// <summary>Gets or sets the lower bound of the range (inclusive).</summary>
    [XmlAttribute("from")]
    public int From { get; set; }

    /// <summary>Gets or sets the upper bound of the range (inclusive).</summary>
    [XmlAttribute("to")]
    public int To { get; set; }
}

/// <summary>
/// Configures the year-format algorithm used by <see cref="NumberToStringConverter.ConvertYear(int)"/>.
/// When present, years within any declared <see cref="SplitRanges"/> are split at the hundreds boundary.
/// </summary>
public class YearFormatType
{
    /// <summary>
    /// Gets or sets the word appended when the year is a round century (remainder == 0).
    /// Example: "hundred" → 1900 reads as "nineteen hundred".
    /// </summary>
    [XmlAttribute("hundredWord")]
    public string? HundredWord { get; set; }

    /// <summary>
    /// Gets or sets the connector inserted before single-digit remainders (1–9).
    /// Example: "oh" → 2005 reads as "twenty oh five".
    /// </summary>
    [XmlAttribute("zeroConnector")]
    public string? ZeroConnector { get; set; }

    /// <summary>
    /// Gets or sets the suffix appended after the year body for negative (BC) years,
    /// replacing the default <c>minus</c> prefix.
    /// Example: <c>"av. J.-C."</c> → -44 reads as "quarante-quatre av. J.-C.".
    /// When absent, negative years use the language's <c>minus</c> template.
    /// </summary>
    [XmlAttribute("beforeChristSuffix")]
    public string? BeforeChristSuffix { get; set; }

    /// <summary>Gets or sets the year ranges for which the split algorithm applies.</summary>
    [XmlElement("SplitRange")]
    public List<YearFormatSplitRangeType> SplitRanges { get; set; } = new();
}

/// <summary>
/// Represents a numbered group of digits used when decomposing large numbers.
/// </summary>
public class GroupType : DigitListType
{
    /// <summary>
    /// Gets or sets the hierarchical level of the group.
    /// </summary>
    [XmlAttribute("level")]
    public int Level { get; set; }
}

/// <summary>
/// Collection wrapper for <see cref="GroupType"/> entries.
/// </summary>
public class GroupsListType
{
    /// <summary>
    /// Gets or sets the ordered groups that participate in formatting.
    /// </summary>
    [XmlElement("Group")]
    public List<GroupType> Groups { get; set; } = null!;

    /// <summary>
    /// Gets or sets the scale indices whose multiplier these tables render (see
    /// <see cref="ScaleScopedGroups"/>), in the shared range syntax (<c>1</c>, <c>2..4</c>, <c>1..</c>);
    /// <see langword="null"/> for the default tables.
    /// </summary>
    [XmlAttribute("onScale")]
    public string? OnScale { get; set; }
}

/// <summary>
/// Describes the suffixes appended to scale names.
/// </summary>
public class SuffixesType
{
    /// <summary>
    /// Gets or sets the suffix values applied to scale prefixes.
    /// </summary>
    [XmlElement(ElementName = "Suffix")]
    public List<string> Values { get; set; } = null!;
}

/// <summary>
/// Holds the static names mapped to particular scales.
/// </summary>
public class StaticNamesType
{
    /// <summary>
    /// Gets or sets the predefined scale names.
    /// </summary>
    [XmlElement(ElementName = "Scale")]
    public List<NumberType> Scales { get; set; } = null!;
}

/// <summary>
/// Configures the prefixes and metadata needed to build number scale names.
/// </summary>
public class NumberScaleType
{
    /// <summary>
    /// Gets or sets a value indicating whether the first letter of generated names should be upper-case.
    /// </summary>
    [XmlAttribute("firstLetterUpperCase")]
    public bool FirstLetterUpperCase { get; set; }

    /// <summary>
    /// Gets or sets the literal inserted when a group value is zero.
    /// </summary>
    [XmlAttribute("voidGroup")]
    public string VoidGroup { get; set; } = null!;

    /// <summary>
    /// Gets or sets the separator used between prefix segments.
    /// </summary>
    [XmlAttribute("groupSeparator")]
    public string GroupSeparator { get; set; } = null!;

    /// <summary>
    /// Gets or sets the junction inserted between the last prefix group and the suffix, or <see langword="null"/>
    /// to use <see cref="GroupSeparator"/> there too.
    /// </summary>
    [XmlAttribute("suffixSeparator")]
    public string? SuffixSeparator { get; set; }

    /// <summary>
    /// Gets or sets the default junction between a group multiplier and its scale noun, or <see langword="null"/>
    /// to use the language separator there (see <c>NumberScale.MultiplierSeparator</c>). An empty string is kept.
    /// </summary>
    [XmlAttribute("multiplierSeparator")]
    public string? MultiplierSeparator { get; set; }

    /// <summary>
    /// Gets or sets the first scale index from which the scales are paired (see <c>NumberScale.PairedScalesFrom</c>),
    /// or 0 (the default) when every scale is named.
    /// </summary>
    [XmlAttribute("pairedScalesFrom")]
    public int PairedScalesFrom { get; set; }

    /// <summary>
    /// Tells <see cref="XmlSerializer"/> to write <c>pairedScalesFrom</c> only when pairing is configured: the XSD
    /// declares a positive integer, so the default 0 is left out.
    /// </summary>
    /// <returns><see langword="true"/> when <see cref="PairedScalesFrom"/> is not 0.</returns>
    [EditorBrowsable(EditorBrowsableState.Never)]
    public bool ShouldSerializePairedScalesFrom() => PairedScalesFrom != 0;

    /// <summary>
    /// Gets or sets the index offset applied when computing scale names.
    /// </summary>
    [XmlAttribute("startIndex")]
    public int StartIndex { get; set; }

    /// <summary>
    /// Gets or sets the static names applied to the first scale levels.
    /// </summary>
    [XmlElement(ElementName = "StaticNames")]
    public StaticNamesType StaticNames { get; set; } = null!;

    /// <summary>
    /// Gets or sets the prefixes used for the 10^0 scale.
    /// </summary>
    [XmlElement(ElementName = "Scale0Prefixes")]
    public DigitListType Scale0Prefixes { get; set; } = null!;

    /// <summary>
    /// Gets or sets the prefixes used for unit multipliers.
    /// </summary>
    [XmlElement(ElementName = "UnitsPrefixes")]
    public DigitListType UnitsPrefixes { get; set; } = null!;

    /// <summary>
    /// Gets or sets the prefixes used for tens multipliers.
    /// </summary>
    [XmlElement(ElementName = "TensPrefixes")]
    public DigitListType TensPrefixes { get; set; } = null!;

    /// <summary>
    /// Gets or sets the prefixes used for hundreds multipliers.
    /// </summary>
    [XmlElement(ElementName = "HundredsPrefixes")]
    public DigitListType HundredsPrefixes { get; set; } = null!;

    /// <summary>
    /// Gets or sets the suffix table associated with scale prefixes.
    /// </summary>
    [XmlElement(ElementName = "Suffixes")]
    public SuffixesType Suffixes { get; set; } = null!;

    /// <summary>
    /// Gets or sets the per-scale lexical forms and selectors (see <see cref="ScaleFormEntry"/>).
    /// </summary>
    [XmlElement(ElementName = "ScaleForm")]
    public List<ScaleFormEntry>? ScaleForms { get; set; }

    /// <summary>
    /// Gets or sets the lexical forms of the generated scale families, by suffix index (see <see cref="GeneratedScaleFormEntry"/>).
    /// </summary>
    [XmlElement(ElementName = "GeneratedScaleForm")]
    public List<GeneratedScaleFormEntry>? GeneratedScaleForms { get; set; }
}
