using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Globalization;
using System.Linq;
using System.Linq.Expressions;
using System.Numerics;
using System.Text;
using System.Text.RegularExpressions;
using Utils.Expressions;
using Utils.Format;
using Utils.Mathematics;
using Utils.Numerics;
using Utils.Objects;
using Utils.Range;
using Utils.String;

namespace Utils.NumberToString
{
    /// <summary>
    /// Provides functionality to convert numbers to their string representation according to a specific culture or custom configuration.
    /// </summary>
    public partial class NumberToStringConverter : INumberToStringConverter
    {

        /// <summary>
        /// Retrieves a number-to-string converter for the specified culture.
        /// </summary>
        /// <param name="culture">The culture to retrieve the converter for.</param>
        /// <returns>The corresponding NumberToStringConverter instance.</returns>
        public static NumberToStringConverter GetConverter(CultureInfo culture) => GetConverter(culture.Name);

        /// <summary>
        /// Retrieves a number-to-string converter for the specified culture name.
        /// Falls back to the English converter when the culture cannot be resolved.
        /// Use <see cref="TryGetConverter(string, out NumberToStringConverter)"/> when a
        /// missing culture should be distinguished from the English fallback.
        /// </summary>
        /// <param name="culture">The name of the culture to retrieve the converter for.</param>
        /// <returns>The corresponding NumberToStringConverter instance.</returns>
        public static NumberToStringConverter GetConverter(string culture)
        {
            ArgumentException.ThrowIfNullOrEmpty(culture);
            culture = culture.Trim();
            if (culture.Length < 2)
                throw new ArgumentException("Culture code must be at least 2 characters.", nameof(culture));

            if (CachedConfigurations.TryGetValue(culture, out var result)) return result;
            // Recursively strip the last BCP-47 subtag (e.g. "zh-Hans-CN" → "zh-Hans" → "zh")
            // until a match is found or only the 2-letter language code remains.
            int lastSep = culture.LastIndexOf('-');
            if (lastSep >= 2) return GetConverter(culture[..lastSep]);
            return CachedConfigurations["EN"];
        }

        /// <summary>
        /// Attempts to retrieve a number-to-string converter for the specified
        /// <see cref="CultureInfo"/>. Unlike <see cref="GetConverter(CultureInfo)"/>, this
        /// method returns <see langword="false"/> rather than falling back to English when the
        /// culture cannot be resolved.
        /// </summary>
        /// <param name="culture">The culture to retrieve the converter for.</param>
        /// <param name="converter">
        /// When this method returns <see langword="true"/>, the resolved converter;
        /// otherwise <see langword="null"/>.
        /// </param>
        /// <returns>
        /// <see langword="true"/> when a converter was found for the culture or any of its
        /// BCP-47 parent tags; <see langword="false"/> otherwise.
        /// </returns>
        public static bool TryGetConverter(CultureInfo? culture, [System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out NumberToStringConverter? converter)
        {
            if (culture is null) { converter = null; return false; }
            return TryGetConverter(culture.Name, out converter);
        }

        /// <summary>
        /// Attempts to retrieve a number-to-string converter for the specified culture name.
        /// Unlike <see cref="GetConverter(string)"/>, this method returns <see langword="false"/>
        /// rather than falling back to English when the culture cannot be resolved. BCP-47 subtags
        /// are stripped recursively (e.g. <c>"zh-Hans-CN"</c> → <c>"zh-Hans"</c> → <c>"zh"</c>)
        /// until a match is found or no more subtags remain.
        /// </summary>
        /// <param name="culture">The culture name to resolve.</param>
        /// <param name="converter">
        /// When this method returns <see langword="true"/>, the resolved converter;
        /// otherwise <see langword="null"/>.
        /// </param>
        /// <returns>
        /// <see langword="true"/> when a converter was found; <see langword="false"/> otherwise.
        /// </returns>
        public static bool TryGetConverter(string culture, [System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out NumberToStringConverter? converter)
        {
            if (string.IsNullOrWhiteSpace(culture) || culture.Trim().Length < 2)
            {
                converter = null;
                return false;
            }
            culture = culture.Trim();
            if (CachedConfigurations.TryGetValue(culture, out converter)) return true;
            int lastSep = culture.LastIndexOf('-');
            if (lastSep >= 2) return TryGetConverter(culture[..lastSep], out converter);
            converter = null;
            return false;
        }

        /// <summary>
        /// Initializes a new instance of the <see cref="NumberToStringConverter"/> class from
        /// a <see cref="NumberToStringConverterOptions"/> object.
        /// </summary>
        /// <param name="options">All configuration parameters.</param>
        public NumberToStringConverter(NumberToStringConverterOptions options)
        {
            ArgumentNullException.ThrowIfNull(options);
            options.Zero.Arg().MustNotBeNull();
            options.Minus.Arg().MustNotBeNull();
            options.Groups.Arg().MustNotBeNull();
            options.Scale.Arg().MustNotBeNull();

            Group = options.Group;

            // Validate Group size: must be in the range [1, _decimalPowersOfTen.Length - 1].
            if (Group <= 0)
                throw new ArgumentOutOfRangeException(nameof(options.Group),
                    $"Group size must be positive; got {Group}.");
            if (Group >= _decimalPowersOfTen.Length)
                throw new ArgumentOutOfRangeException(nameof(options.Group),
                    $"Group size must be between 1 and {_decimalPowersOfTen.Length - 1}; got {Group}.");

            Separator = options.Separator ?? " ";
            GroupSeparator = options.GroupSeparator ?? "";
            Zero = options.Zero!;
            Minus = options.Minus!;
            DecimalSeparator = options.DecimalSeparator ?? ",";

            // Validate options.Groups before building the immutable snapshot so that failures
            // produce a precise diagnostic rather than a raw NullReferenceException from LINQ.
            ValidateGroupsSource(options.Groups!, nameof(options.Groups));

            // Conversions read private deep copies (see CompileGroupTables); the exposed Groups is another
            // copy, so neither the source options nor the exposed digits can alter this converter.
            CompileGroupTables(options);
            CompileGroupPattern(options.GroupPattern);
            Groups = _defaultGroupTable.Digits.ToImmutableDictionary(
                kv => kv.Key,
                kv => (IReadOnlyDictionary<long, DigitType>)kv.Value.ToImmutableDictionary(d => d.Key, d => CopyDigit(d.Value)));
            Exceptions = (options.Exceptions ?? new Dictionary<long, string>()).ToImmutableDictionary();
            Replacements = (options.Replacements ?? Array.Empty<ReplacementRule>())
                .Select(r => r ?? throw new ArgumentNullException(nameof(options), "Replacement entries must not be null."))
                .ToImmutableArray();
            // Rules with onValue require numeric-value-aware evaluation and are excluded from the
            // fast-path dictionaries.
            var globalUnfiltered = Replacements.Where(r => r.OnScale is null && r.OnValue is null).ToImmutableArray();
            var duplicateKeys = globalUnfiltered
                .GroupBy(r => r.OldValue, StringComparer.Ordinal)
                .Where(g => g.Count() > 1)
                .Select(g => g.Key)
                .ToList();
            if (duplicateKeys.Count > 0)
                throw new InvalidOperationException(
                    $"Duplicate exact replacement keys are not allowed. " +
                    $"Conflicting OldValue(s): {string.Join(", ", duplicateKeys.Select(k => $"'{k}'"))}.");
            _replacementLookup = globalUnfiltered.ToImmutableDictionary(r => r.OldValue, r => r.NewValue, StringComparer.Ordinal);
            _substringReplacements = globalUnfiltered.Where(r =>
                r.Scope is ReplacementScope.Anywhere or ReplacementScope.StartsWith or ReplacementScope.EndsWith)
                .ToImmutableArray();
            _valueFilteredGlobalReplacements = Replacements
                .Where(r => r.OnScale is null && r.OnValue is not null)
                .ToImmutableArray();
            _scaleReplacements = Replacements
                .Where(r => r.OnScale is not null)
                .ToImmutableArray();
            Scale = options.Scale!;
            ValidatePairedScaleWidths();
            // Override-only snapshots, taken once: CompileScaleForms validates exactly these copies, and
            // they are what a clone receives, so the singular/plural synthesized from this Scale never
            // become explicit overrides of a clone built on another Scale.
            _scaleFormOverrides = (options.ScaleForms ?? ImmutableDictionary<int, LexicalFormSet>.Empty).ToImmutableDictionary();
            _scaleFormSelectorOverrides = (options.ScaleFormSelectors ?? ImmutableDictionary<int, ILexicalFormSelector>.Empty).ToImmutableDictionary();
            // The forced-variant keys are checked here; their values are canonicalized below, with the dimensions.
            _scaleForms = CompileScaleForms(_scaleFormOverrides, _scaleFormSelectorOverrides, options.ScaleFormMultiplierForcedVariants);
            _scaleFormsPublic = _scaleForms.ToImmutableDictionary(kv => kv.Key, kv => kv.Value.Forms);
            _scaleFormSelectorsPublic = _scaleForms.ToImmutableDictionary(kv => kv.Key, kv => kv.Value.Selector);
            _scaleFormMultiplierSeparators = CompileScaleFormMultiplierSeparators(options.ScaleFormMultiplierSeparators);
            LanguageSpecifics = options.LanguageSpecifics ?? new DefaultNumberToStringLanguageSpecifics();
            LanguageIdentifier = options.LanguageIdentifier ?? string.Empty;
            _rawAdjustFunction = options.AdjustFunction;
            AdjustFunction = input => LanguageSpecifics.FinalizeWriting(LanguageIdentifier, (_rawAdjustFunction ?? (s => s))(input));
            Fractions = options.Fractions?.ToImmutableDictionary() ?? ImmutableDictionary<int, string>.Empty;
            // Fraction keys represent the number of decimal digits in the denominator (e.g. 2 → hundredths).
            // Only non-positive keys are rejected here: zero or negative digit counts are meaningless.
            // There is no upper bound because ConvertFraction(BigInteger, BigInteger) can resolve
            // denominators beyond decimal precision (e.g. 10^29). The decimal path naturally caps at 28
            // because string.Length of the fractional part of a decimal never exceeds 28.
            foreach (var (fracKey, fracName) in Fractions)
            {
                if (fracKey < 1)
                    throw new ArgumentOutOfRangeException(nameof(options.Fractions),
                        $"Fraction digit key {fracKey} is invalid; keys must be ≥ 1 (representing the denominator digit count).");
                if (string.IsNullOrWhiteSpace(fracName))
                    throw new ArgumentException(
                        $"Fraction with key {fracKey} has a null, empty, or whitespace name.", nameof(options.Fractions));
            }
            {
                var fractionForced = options.FractionForcedVariants ?? ImmutableDictionary<int, ForcedVariantSet>.Empty;
                foreach (var key in fractionForced.Keys)
                {
                    if (!Fractions.ContainsKey(key))
                        throw new ArgumentException($"FractionForcedVariants key '{key}' has no matching Fractions entry.", nameof(options.FractionForcedVariants));
                }
                _fractionForcedVariants = fractionForced
                    .Where(kv => kv.Value != null && !kv.Value.IsEmpty)
                    .ToImmutableDictionary(kv => kv.Key, kv => kv.Value);
            }
            MaxNumber = options.MaxNumber;
            if (MaxNumber.HasValue && MaxNumber.Value < 0)
                throw new ArgumentOutOfRangeException(nameof(options.MaxNumber),
                    $"MaxNumber must be non-negative when specified; got {MaxNumber.Value}.");
            FractionSeparator = string.IsNullOrWhiteSpace(options.FractionSeparator) ? "/" : options.FractionSeparator;
            DecimalDigitByDigitMaxDigits = options.DecimalDigitByDigitMaxDigits;
            if (DecimalDigitByDigitMaxDigits < 0)
                throw new ArgumentOutOfRangeException(nameof(options.DecimalDigitByDigitMaxDigits),
                    $"DecimalDigitByDigitMaxDigits must be non-negative when specified; got {DecimalDigitByDigitMaxDigits}.");
            MixedFractionSeparator = string.IsNullOrWhiteSpace(options.MixedFractionSeparator) ? null : options.MixedFractionSeparator;
            var decimalDigitForms = options.DecimalDigitForms ?? new Dictionary<int, string>();
            foreach (var (digit, form) in decimalDigitForms)
            {
                if (digit is < 0 or > 9)
                    throw new ArgumentOutOfRangeException(nameof(options.DecimalDigitForms), $"DecimalDigitForms key must be a digit 0-9; got {digit}.");
                if (string.IsNullOrWhiteSpace(form))
                    throw new ArgumentException($"DecimalDigitForms[{digit}] must be non-empty.", nameof(options.DecimalDigitForms));
            }
            DecimalDigitForms = decimalDigitForms.ToImmutableDictionary();

            OrdinalSuffix = options.OrdinalSuffix;
            OrdinalRemoveTrailing = options.OrdinalRemoveTrailing;
            OrdinalExceptions = (options.OrdinalExceptions ?? new Dictionary<long, string>()).ToImmutableDictionary();
            OrdinalWordRules = (options.OrdinalWordRules ?? new Dictionary<string, string>()).ToImmutableDictionary();
            _ordinalStemRules = CompileOrdinalStemRules(options.OrdinalStemRules, nameof(options.OrdinalStemRules));
            OrdinalStemRules = _ordinalStemRules;
            _ordinalReplacements = CompileOrdinalReplacements(options.OrdinalReplacements, nameof(options.OrdinalReplacements));
            OrdinalReplacements = _ordinalReplacements;
            CompileOrdinalCompositionRules(options.OrdinalScaleRules, options.OrdinalCompositionRules);
            OrdinalPrefix = options.OrdinalPrefix;
            OrdinalVariants = (options.OrdinalVariants ?? []).ToImmutableArray();
            foreach (var ordinalVariant in OrdinalVariants)
                CompileOrdinalReplacements(ordinalVariant.Replacements, nameof(options.OrdinalVariants));

            VariantDimensions = (options.VariantDimensions ?? []).ToImmutableArray();
            // Clock-time rules canonicalize forced variants during compilation.
            _dimensionIndex = VariantDimensions
                .SelectMany(d => string.IsNullOrEmpty(d.LocalName)
                    ? (IEnumerable<(string, VariantDimension)>)[(d.Name, d)]
                    : [(d.Name, d), (d.LocalName, d)])
                .ToImmutableDictionary(t => t.Item1, t => t.Item2, StringComparer.OrdinalIgnoreCase);
            VariantRules = (options.VariantRules ?? []).ToImmutableArray();
            _sortedVariantRules = [.. VariantRules.OrderBy(r => r.Specificity).ThenBy(r => r.Priority)];
            _hasScaleSpecificVariantRules = VariantRules.Any(r => r.Replacements.Any(rr => rr.OnScale is not null));
            Triggers = (options.Triggers ?? []).ToImmutableArray();
            _yearFormat = options.YearFormat;
            Multiplicatives = options.Multiplicatives?.ToImmutableDictionary() ?? ImmutableDictionary<int, string>.Empty;
            MultiplicativeSuffix = options.MultiplicativeSuffix;
            _groupConnector = options.GroupConnector;
            _groupConnectorThreshold = options.GroupConnectorThreshold;
            _intraGroupConnector = options.IntraGroupConnector;
            _intraGroupConnectorThreshold = options.IntraGroupConnectorThreshold;
            _scaleConnector = options.ScaleConnector;
            _scaleConnectorThreshold = options.ScaleConnectorThreshold;
            _scaleConnectorRules = options.ScaleConnectorRules;
            _finalComponentConnector = string.IsNullOrWhiteSpace(options.FinalComponentConnector) ? null : options.FinalComponentConnector;
            _finalGroupConnector = string.IsNullOrWhiteSpace(options.FinalGroupConnector) ? null : options.FinalGroupConnector;
            _internalZeroGroupString = string.IsNullOrWhiteSpace(options.InternalZeroGroupString) ? null : options.InternalZeroGroupString;
            ValidateFinalComponentConnector();
            // Needs the group tables, Exceptions and the intra-group connector: edge validation renders
            // the actual lower constituents of each table through ConvertGroup.
            CompileAllFusions();
            {
                var rawTimeUnits = options.TimeUnits ?? ImmutableDictionary<string, (string Singular, string Plural, string? Count1Form)>.Empty;
                var timeUnitForced = options.TimeUnitForcedVariants ?? ImmutableDictionary<string, ForcedVariantSet>.Empty;
                var timeUnitForms = options.TimeUnitForms ?? ImmutableDictionary<string, LexicalFormSet>.Empty;
                var timeUnitSelectors = options.TimeUnitFormSelectors ?? ImmutableDictionary<string, ILexicalFormSelector>.Empty;
                foreach (var key in timeUnitForced.Keys)
                {
                    if (!rawTimeUnits.ContainsKey(key))
                        throw new ArgumentException($"TimeUnitForcedVariants key '{key}' has no matching TimeUnits entry.", nameof(options));
                }
                foreach (var key in timeUnitForms.Keys)
                {
                    if (!rawTimeUnits.ContainsKey(key))
                        throw new ArgumentException($"TimeUnitForms key '{key}' has no matching TimeUnits entry.", nameof(options));
                }
                foreach (var key in timeUnitSelectors.Keys)
                {
                    if (!rawTimeUnits.ContainsKey(key))
                        throw new ArgumentException($"TimeUnitFormSelectors key '{key}' has no matching TimeUnits entry.", nameof(options));
                }
                _timeUnits = rawTimeUnits.ToImmutableDictionary(
                    kv => kv.Key,
                    kv =>
                    {
                        var baseForms = LexicalFormSet.Create(("singular", kv.Value.Singular), ("plural", kv.Value.Plural));
                        var forms = timeUnitForms.TryGetValue(kv.Key, out var overrideForms) && overrideForms != null
                            ? baseForms.MergeOverriddenBy(overrideForms) : baseForms;
                        var selector = timeUnitSelectors.TryGetValue(kv.Key, out var overrideSelector) && overrideSelector != null
                            ? overrideSelector : DefaultLexicalFormSelector.Instance;
                        return new TimeUnitDefinition(kv.Value.Singular, kv.Value.Plural, kv.Value.Count1Form,
                            timeUnitForced.TryGetValue(kv.Key, out var forcedVariants) && forcedVariants != null ? forcedVariants : ForcedVariantSet.Empty,
                            forms, selector);
                    });
                // _timeUnitFormOverrides/_timeUnitFormSelectorOverrides retain only the entries
                // actually configured as overrides here — never every unit's synthesized default —
                // so cloning a converter and narrowing its TimeUnits (see
                // NumberToStringConverterOptions(NumberToStringConverter)) never resurrects a
                // TimeUnitForms/TimeUnitFormSelectors entry for a unit that no longer exists. This
                // internal, override-only snapshot is distinct from the public TimeUnitForms/
                // TimeUnitFormSelectors properties, which report the EFFECTIVE per-unit state (see
                // below, computed from _timeUnits once it is finalized).
                _timeUnitFormOverrides = timeUnitForms
                    .Where(kv => kv.Value != null && !kv.Value.IsEmpty)
                    .ToImmutableDictionary(kv => kv.Key, kv => kv.Value);
                _timeUnitFormSelectorOverrides = timeUnitSelectors
                    .Where(kv => kv.Value != null)
                    .ToImmutableDictionary(kv => kv.Key, kv => kv.Value);
            }
            {
                var specialHours = options.SpecialHours ?? [];
                var builder = ImmutableDictionary.CreateBuilder<int, SpecialHourRule>();
                foreach (var rule in specialHours)
                {
                    if (rule is null)
                        throw new ArgumentException("SpecialHours entries must not be null.", nameof(options.SpecialHours));
                    if (rule.Hour is < 0 or > 23)
                        throw new ArgumentOutOfRangeException(nameof(options.SpecialHours),
                            $"SpecialHours[{rule.Hour}] must be between 0 and 23; got {rule.Hour}.");
                    if (string.IsNullOrWhiteSpace(rule.Value))
                        throw new ArgumentException($"SpecialHours[{rule.Hour}].Value must not be empty or whitespace.", nameof(options.SpecialHours));
                    if (!builder.TryAdd(rule.Hour, rule))
                        throw new ArgumentException($"SpecialHours has more than one rule for hour {rule.Hour}.", nameof(options.SpecialHours));
                }
                _specialHours = builder.ToImmutable();
            }
            (_clockTime, _clockRules) = CompileClockTime(options.ClockTime);
            _datePattern = options.DatePattern;
            _datePatternSegments = _datePattern == null ? [] : ParseDatePattern(_datePattern, LanguageIdentifier);
            _dateFirstDay = options.DateFirstDay;
            _dateFirstCardinalDay = options.DateFirstCardinalDay;
            _dateTimeConnector = options.DateTimeConnector;
            _dateCulture = _datePattern != null ? TryGetDateCultureInfo(LanguageIdentifier) : null;
            ValidateVariantReferences(this, LanguageIdentifier.Length > 0 ? LanguageIdentifier : "programmatic");

            // Canonicalize every constituent's ForcedVariants now that _dimensionIndex exists: any
            // alias (e.g. French "genre") is resolved to its declared canonical name ("gender") so
            // the runtime overlay always matches VariantRules, which key exclusively on canonical
            // names. A canonical/alias pair forcing the same dimension is rejected as a duplicate.
            _timeUnits = _timeUnits.ToImmutableDictionary(
                kv => kv.Key,
                kv => kv.Value with { ForcedVariants = CanonicalizeForcedVariants(kv.Value.ForcedVariants, $"TimeUnits[{kv.Key}]") });
            _timeUnitsPublic = _timeUnits.ToImmutableDictionary(kv => kv.Key, kv => (kv.Value.Singular, kv.Value.Plural, kv.Value.Count1Form));
            _timeUnitForcedVariantsPublic = _timeUnits
                .Where(kv => !kv.Value.ForcedVariants.IsEmpty)
                .ToImmutableDictionary(kv => kv.Key, kv => kv.Value.ForcedVariants);
            // Effective views: every TimeUnits key is present, each mapped to the Forms/Selector
            // TimeUnitDefinition already resolved (base singular/plural merged with any override,
            // and DefaultLexicalFormSelector when no selector override was configured) — distinct
            // from the override-only _timeUnitFormOverrides/_timeUnitFormSelectorOverrides above,
            // which exist solely to support safe cloning.
            _timeUnitFormsPublic = _timeUnits.ToImmutableDictionary(kv => kv.Key, kv => kv.Value.Forms);
            _timeUnitFormSelectorsPublic = _timeUnits.ToImmutableDictionary(kv => kv.Key, kv => kv.Value.Selector);

            _currencyForcedVariants = CanonicalizeForcedVariants(options.CurrencyForcedVariants ?? ForcedVariantSet.Empty, "Currency");
            (_currencyTerminalScaleConnector, _currencyTerminalScales) =
                CompileCurrencyTerminalScales(options.CurrencyTerminalScaleConnector, options.CurrencyTerminalScales);
            CurrencyTerminalScales = _currencyTerminalScales is null ? null : options.CurrencyTerminalScales;
            _currencyNounConnector = options.CurrencyNounConnector;
            _effectiveCurrencyNounConnector = CompileCurrencyNounConnector(
                _currencyNounConnector, _currencyTerminalScaleConnector, _currencyTerminalScales);
            _currencyReplacements = CompileCurrencyReplacements(options.CurrencyReplacements);

            _fractionForcedVariants = _fractionForcedVariants.ToImmutableDictionary(
                kv => kv.Key,
                kv => CanonicalizeForcedVariants(kv.Value, $"Fractions[{kv.Key}]"));

            // Needs the variant dimensions (forced-variant canonicalization, default query) and the group
            // divisors (selector probe), all compiled above.
            _defaultVariantQuery = BuildVariantQuery([]);
            _generatedScaleForms = CompileGeneratedScaleForms(options.GeneratedScaleForms);
            _generatedScaleFormBySuffix = _generatedScaleForms.Count == 0
                ? []
                : Enumerable.Range(0, Scale.ScaleSuffixes.Count)
                    .Select(index => _generatedScaleForms.TryGetValue(index, out var form) ? form : null)
                    .ToArray();
            _scaleForms = CanonicalizeScaleFormForcedVariants(_scaleForms);
            _scaleFormMultiplierForcedVariants = _scaleForms
                .Where(kv => kv.Value.MultiplierForcedVariants.Count != 0)
                .ToImmutableDictionary(kv => kv.Key, kv => (IReadOnlyDictionary<string, ForcedVariantSet>)kv.Value.MultiplierForcedVariants);
            // Generated forms keep their historical condition (any entry); an exact form only when it forces variants.
            _scaleFormsMayForceVariants = _generatedScaleFormBySuffix.Length != 0 || _scaleFormMultiplierForcedVariants.Count != 0;

            CompileAndValidateRulePrecedence();
        }

        /// <summary>
        /// Default grouping size (e.g., thousands)
        /// </summary>
        public int Group { get; } = 3;

        /// <summary>
        /// Gets the configured digit widths of the successive groups from the units upward, the last width
        /// repeating (see <see cref="NumberToStringConverterOptions.GroupPattern"/>); empty when every group
        /// has the width of the digit tables.
        /// </summary>
        public IReadOnlyList<int> GroupPattern => _groupPattern;
        /// <summary>
        /// Separator between groups of digits
        /// </summary>
        public string Separator { get; }
        /// <summary>
        /// Separator between different groups (e.g., thousands, millions)
        /// </summary>
        public string GroupSeparator { get; }
        /// <summary>
        /// String representation of zero
        /// </summary>
        public string Zero { get; }
        /// <summary>
        /// String representation of the minus sign
        /// </summary>
        public string Minus { get; }
        /// <summary>
        /// Word used as decimal separator
        /// </summary>
        public string DecimalSeparator { get; }
        /// <summary>
        /// Function to adjust the final output string
        /// </summary>
        public Func<string, string> AdjustFunction { get; }
        /// <summary>
        /// Gets the language-specific finalizer applied to produced texts.
        /// </summary>
        public INumberToStringLanguageSpecifics LanguageSpecifics { get; }
        /// <summary>
        /// Gets the language identifier used when finalizing written values.
        /// </summary>
        public string LanguageIdentifier { get; }
        /// <summary>
        /// Special cases for specific numbers
        /// </summary>
        public IReadOnlyDictionary<long, string> Exceptions { get; }
        /// <summary>
        /// Replacements for specific text segments
        /// </summary>
        public IReadOnlyList<ReplacementRule> Replacements { get; }
        /// <summary>
        /// Names for decimal fractions by digit count
        /// </summary>
        public IReadOnlyDictionary<int, string> Fractions { get; }

        /// <summary>
        /// Gets the non-empty <see cref="ForcedVariantSet"/> declared per fraction digit-count key,
        /// keyed like <see cref="Fractions"/>. A key absent from this dictionary forces nothing.
        /// </summary>
        public IReadOnlyDictionary<int, ForcedVariantSet> FractionForcedVariants => _fractionForcedVariants;
        /// <summary>
        /// Gets the connector used when expressing non-decimal fractions.
        /// </summary>
        public string FractionSeparator { get; }
        /// <summary>
        /// Gets the largest number of decimal digits that <see cref="DecimalReadingMode.LanguageDefault"/> reads digit
        /// by digit when no <see cref="Fractions"/> entry matches the digit count (<c>0</c>: never), or
        /// <see langword="null"/> when that fallback is unlimited.
        /// </summary>
        public int? DecimalDigitByDigitMaxDigits { get; }
        /// <summary>
        /// Gets the connector joining a non-zero integer part to a named decimal fraction in
        /// <see cref="DecimalReadingMode.MathematicalFraction"/>, or <see langword="null"/> when the language declares
        /// none (that mode then supports a zero integer part only).
        /// </summary>
        public string? MixedFractionSeparator { get; }
        /// <summary>
        /// Gets the forms of the pronounced decimal digits that differ from the default (<see cref="Zero"/> for 0, the
        /// standalone cardinal fragment for 1–9), keyed by digit.
        /// </summary>
        public IReadOnlyDictionary<int, string> DecimalDigitForms { get; }
        /// <summary>
        /// Maximum absolute value that may be passed to <see cref="Convert(BigInteger, string[])"/>,
        /// or <see langword="null"/> when unlimited.
        /// </summary>
        /// <remarks>
        /// <para>
        /// The limit is enforced on the <em>cardinal</em> component only.
        /// Composite overloads that internally call <see cref="Convert(BigInteger, string[])"/>
        /// therefore enforce it on their integer / units component:
        /// </para>
        /// <list type="bullet">
        ///   <item><description>
        ///     <c>Convert(decimal, …)</c> — checks the truncated integer part.
        ///     A value such as <c>1.9m</c> with <c>MaxNumber = 1</c> succeeds because the
        ///     integer part is 1, while <c>2.1m</c> fails because the integer part is 2.
        ///   </description></item>
        ///   <item><description>
        ///     <c>ConvertCurrency(…)</c> — checks the units (whole-currency) component.
        ///   </description></item>
        /// </list>
        /// <para>
        ///   <c>ConvertOrdinal</c>, <c>ConvertYear</c>, and <c>ConvertMultiplicative</c> are
        ///   separate conversion surfaces and are not constrained by this property.
        /// </para>
        /// <para>
        ///   Must be non-negative when specified; a negative value is rejected at construction
        ///   with <see cref="ArgumentOutOfRangeException"/>.
        /// </para>
        /// </remarks>
        public BigInteger? MaxNumber { get; }
        /// <summary>
        /// Gets the effective lexical forms of each scale noun configured with
        /// <see cref="NumberToStringConverterOptions.ScaleForms"/> or
        /// <see cref="NumberToStringConverterOptions.ScaleFormSelectors"/>, keyed by scale index
        /// (synthesized "singular"/"plural" merged with the configured overrides). Scales absent
        /// from this dictionary use the historical singular/plural scale name.
        /// </summary>
        public IReadOnlyDictionary<int, LexicalFormSet> ScaleForms => _scaleFormsPublic;

        /// <summary>
        /// Gets the effective lexical form selector of each scale listed in <see cref="ScaleForms"/>
        /// (<see cref="DefaultLexicalFormSelector"/> when none was configured).
        /// </summary>
        public IReadOnlyDictionary<int, ILexicalFormSelector> ScaleFormSelectors => _scaleFormSelectorsPublic;

        /// <summary>
        /// Gets the variants that the forms of each exact scale noun force on the multiplier they govern, keyed by
        /// scale index then form key, canonicalized for this language
        /// (see <see cref="NumberToStringConverterOptions.ScaleFormMultiplierForcedVariants"/>). Only the scales with at
        /// least one forcing form are listed; empty when none is configured.
        /// </summary>
        public IReadOnlyDictionary<int, IReadOnlyDictionary<string, ForcedVariantSet>> ScaleFormMultiplierForcedVariants => _scaleFormMultiplierForcedVariants;

        /// <summary>
        /// Gets only the explicitly configured scale forms, unlike the effective <see cref="ScaleForms"/>.
        /// Used by <c>NumberToStringConverterOptions(NumberToStringConverter)</c> so that a clone built
        /// on another <see cref="NumberScale"/> re-synthesizes its own singular/plural names.
        /// </summary>
        internal IReadOnlyDictionary<int, LexicalFormSet> ScaleFormOverrides => _scaleFormOverrides;

        /// <summary>
        /// Gets only the explicitly configured scale form selectors, unlike the effective
        /// <see cref="ScaleFormSelectors"/> (which fills in <see cref="DefaultLexicalFormSelector"/>).
        /// </summary>
        internal IReadOnlyDictionary<int, ILexicalFormSelector> ScaleFormSelectorOverrides => _scaleFormSelectorOverrides;

        /// <summary>
        /// Gets the configured junction between a group multiplier and the scale noun of each exact scale, keyed by
        /// scale index (see <see cref="NumberToStringConverterOptions.ScaleFormMultiplierSeparators"/>). A scale absent
        /// from this dictionary uses <see cref="NumberScale.MultiplierSeparator"/>, or <see cref="Separator"/>.
        /// </summary>
        public IReadOnlyDictionary<int, string> ScaleFormMultiplierSeparators => _scaleFormMultiplierSeparators;

        /// <summary>
        /// Gets the lexical forms of the generated scale nouns, keyed by <see cref="NumberScale.ScaleSuffixes"/>
        /// index (see <see cref="NumberToStringConverterOptions.GeneratedScaleForms"/>), with their forced
        /// variants canonicalized for this language. Empty when none is configured.
        /// </summary>
        public IReadOnlyDictionary<int, GeneratedScaleForm> GeneratedScaleForms => _generatedScaleForms;

        /// <summary>
        /// Gets the default digit tables keyed by group level, then by digit (see also
        /// <see cref="ScaleScopedGroups"/>). The digits are copies: changing them never affects this converter.
        /// </summary>
        public IReadOnlyDictionary<int, IReadOnlyDictionary<long, DigitType>> Groups { get; }
        /// <summary>
        /// Scale definition for large numbers
        /// </summary>
        public NumberScale Scale { get; }

        /// <summary>
        /// Ordinal suffix appended to the last word of the cardinal when no word-level rule matches.
        /// </summary>
        public string? OrdinalSuffix { get; }

        /// <summary>
        /// Trailing string to remove from the last cardinal word before appending <see cref="OrdinalSuffix"/>.
        /// When set, the string is stripped from the end of the last word only if it ends with this value.
        /// </summary>
        public string? OrdinalRemoveTrailing { get; }

        /// <summary>
        /// Integer-level ordinal exceptions (whole number → ordinal text).
        /// </summary>
        public IReadOnlyDictionary<long, string> OrdinalExceptions { get; }

        /// <summary>
        /// Word-level ordinal transformation rules applied to the last word of the cardinal.
        /// </summary>
        public IReadOnlyDictionary<string, string> OrdinalWordRules { get; }

        /// <summary>
        /// Stem rules rewriting the ending of the last cardinal word before the effective ordinal
        /// suffix is appended, snapshotted at construction and sorted longest <see cref="OrdinalStemRule.From"/> first.
        /// </summary>
        public IReadOnlyList<OrdinalStemRule> OrdinalStemRules { get; }

        /// <summary>
        /// Ordinal-only replacements applied to the assembled cardinal before the ordinal
        /// transformation, snapshotted at construction (see
        /// <see cref="NumberToStringConverterOptions.OrdinalReplacements"/>).
        /// </summary>
        public IReadOnlyList<ReplacementRule> OrdinalReplacements { get; }

        /// <summary>
        /// Prefix prepended to the whole ordinal result after <see cref="AdjustFunction"/> is applied.
        /// </summary>
        public string? OrdinalPrefix { get; }

        /// <summary>
        /// Variant-specific ordinal rules applied when their dimension constraints match the active variant query.
        /// </summary>
        public IReadOnlyList<OrdinalVariantRule> OrdinalVariants { get; }

        /// <summary>
        /// Declared variant dimensions for this language (e.g. "gender", "case").
        /// The first value of each dimension is the default when no explicit variant is requested.
        /// </summary>
        public IReadOnlyList<VariantDimension> VariantDimensions { get; }

        /// <summary>
        /// Variant rules that map dimension constraints to replacement rules.
        /// Applied in order of ascending specificity between raw adjustment and finalization.
        /// </summary>
        public IReadOnlyList<VariantRule> VariantRules { get; }

        /// <summary>
        /// Trigger rules applied at specific points in the conversion pipeline.
        /// Processed in declaration order.
        /// </summary>
        public IReadOnlyList<TriggerRule> Triggers { get; }

        private readonly YearFormatOptions? _yearFormat;

        /// <summary>Year-format options, or <see langword="null"/> when not configured.</summary>
        internal YearFormatOptions? YearFormat => _yearFormat;

        /// <summary>Named multiplicative forms keyed by multiplier value.</summary>
        public IReadOnlyDictionary<int, string> Multiplicatives { get; }

        /// <summary>Suffix used for unnamed multiplicatives (e.g. " times").</summary>
        public string? MultiplicativeSuffix { get; }

        /// <summary>When <see langword="true"/>, calling <see cref="ConvertMultiplicative"/> will produce a result.</summary>
        public bool SupportsMultiplicative => Multiplicatives.Count > 0 || MultiplicativeSuffix != null;

        /// <summary>Gets the group connector used between scale groups when the lower group is small.</summary>
        public string? GroupConnector => _groupConnector;

        /// <summary>Gets the threshold below which the group connector is used.</summary>
        public int GroupConnectorThreshold => (int)_groupConnectorThreshold;

        /// <summary>Gets the intra-group connector inserted between hundreds and lower parts (e.g. "linh" for VN).</summary>
        public string? IntraGroupConnector => _intraGroupConnector;

        /// <summary>Gets the threshold below which the intra-group connector is inserted.</summary>
        public int IntraGroupConnectorThreshold => (int)_intraGroupConnectorThreshold;

        /// <summary>Gets the connector inserted between a group's digit text and the scale name when the group value ≥ threshold (e.g. "de" for Romanian).</summary>
        public string? ScaleConnector => _scaleConnector;

        /// <summary>Gets the threshold at or above which <see cref="ScaleConnector"/> is inserted.</summary>
        public int ScaleConnectorThreshold => (int)_scaleConnectorThreshold;

        /// <summary>
        /// Gets the configured contextual scale connector (NTS-53), or <see langword="null"/> when only the legacy
        /// <see cref="ScaleConnector"/> shorthand applies (see <see cref="NumberToStringConverterOptions.ScaleConnectorRules"/>).
        /// The shorthand keeps being reported by <see cref="ScaleConnector"/> and <see cref="ScaleConnectorThreshold"/>,
        /// never merged into this instance, so a clone through <see cref="NumberToStringConverterOptions"/> is identical.
        /// </summary>
        public ScaleConnectorRules? ScaleConnectorRules => _scaleConnectorRules;

        /// <summary>
        /// Gets the connector placed before the last additive component of every numeral phrase (e.g. "и" for
        /// Bulgarian), or <see langword="null"/> when the language declares none
        /// (see <see cref="NumberToStringConverterOptions.FinalComponentConnector"/>).
        /// </summary>
        public string? FinalComponentConnector => _finalComponentConnector;

        /// <summary>
        /// Gets the connector placed between groups only, before the last non-zero group of every numeral phrase (e.g.
        /// "eta" for Basque), or <see langword="null"/> when the language declares none
        /// (see <see cref="NumberToStringConverterOptions.FinalGroupConnector"/>).
        /// </summary>
        public string? FinalGroupConnector => _finalGroupConnector;

        /// <summary>
        /// Gets the multiplier text of a whole zero group read between a higher and a lower non-zero group (e.g. "không"
        /// for Vietnamese), or <see langword="null"/> when such groups are skipped
        /// (see <see cref="NumberToStringConverterOptions.InternalZeroGroupString"/>).
        /// </summary>
        public string? InternalZeroGroupString => _internalZeroGroupString;

        /// <summary>
        /// Gets the canonicalized variants forced on the numeral of every currency amount (e.g. <c>form=attributive</c>
        /// for Spanish), or <see cref="ForcedVariantSet.Empty"/> when the language forces none
        /// (see <see cref="NumberToStringConverterOptions.CurrencyForcedVariants"/>).
        /// </summary>
        public ForcedVariantSet CurrencyForcedVariants => _currencyForcedVariants;

        /// <summary>
        /// Gets the legacy (NTS-51) connector placed between a currency numeral ending on a scale of
        /// <see cref="CurrencyTerminalScales"/> and its noun, or <see langword="null"/> when it was not configured through
        /// that shorthand (see <see cref="NumberToStringConverterOptions.CurrencyTerminalScaleConnector"/>; a
        /// <see cref="CurrencyNounConnector"/> is reported there instead).
        /// </summary>
        public string? CurrencyTerminalScaleConnector => _currencyTerminalScaleConnector;

        /// <summary>
        /// Gets the range expression of the scales taking the legacy <see cref="CurrencyTerminalScaleConnector"/>, or
        /// <see langword="null"/> (see <see cref="NumberToStringConverterOptions.CurrencyTerminalScales"/>).
        /// </summary>
        public string? CurrencyTerminalScales { get; }

        /// <summary>
        /// Gets the connector between a currency numeral and its noun configured as a default with contextual
        /// substitutions (NTS-52), or <see langword="null"/> when none is configured that way
        /// (see <see cref="NumberToStringConverterOptions.CurrencyNounConnector"/>). The legacy
        /// <see cref="CurrencyTerminalScaleConnector"/> shorthand is not reported here.
        /// </summary>
        public CurrencyNounConnector? CurrencyNounConnector => _currencyNounConnector;

        /// <summary>
        /// Gets the replacements applied to the numeral of a currency amount before its noun (e.g. Italian <c>uno</c> →
        /// <c>un</c>), empty when the language declares none
        /// (see <see cref="NumberToStringConverterOptions.CurrencyReplacements"/>).
        /// </summary>
        public IReadOnlyList<CurrencyReplacementRule> CurrencyReplacements => _currencyReplacements;

        /// <inheritdoc/>
        public bool SupportsTimeConversion => _timeUnits.Count > 0;

        /// <summary>Gets whether idiomatic clock-time conversion is configured.</summary>
        public bool SupportsClockTimeConversion => _clockTime != null;

        /// <inheritdoc/>
        public bool SupportsDateConversion => _datePattern != null;

        /// <summary>
        /// Gets a value indicating whether <see cref="Convert(DateOnly, string[])"/> can produce
        /// localized month names. When <see langword="false"/>, the month token is emitted as a
        /// decimal number because <see cref="LanguageIdentifier"/> does not resolve to a known
        /// system culture. This is resolved once at construction time.
        /// </summary>
        public bool SupportsLocalizableMonthNames => _dateCulture != null;

        /// <summary>Gets the time units for time conversion (hours, minutes, seconds).</summary>
        public IReadOnlyDictionary<string, (string Singular, string Plural, string? Count1Form)> TimeUnits => _timeUnitsPublic;

        /// <summary>
        /// Gets the non-empty <see cref="ForcedVariantSet"/> declared per time unit, keyed like
        /// <see cref="TimeUnits"/>. A unit absent from this dictionary forces nothing (identical to
        /// pre-NTS-04 behavior); its numeral fragment uses only the caller-supplied/default variant query.
        /// </summary>
        public IReadOnlyDictionary<string, ForcedVariantSet> TimeUnitForcedVariants => _timeUnitForcedVariantsPublic;

        /// <summary>
        /// Gets the effective <see cref="LexicalFormSet"/> per time unit, keyed like
        /// <see cref="TimeUnits"/>. Always includes at least "singular"/"plural", synthesized from
        /// <see cref="TimeUnits"/> when no explicit override was configured.
        /// </summary>
        public IReadOnlyDictionary<string, LexicalFormSet> TimeUnitForms => _timeUnitFormsPublic;

        /// <summary>
        /// Gets the effective <see cref="ILexicalFormSelector"/> per time unit, keyed like
        /// <see cref="TimeUnits"/>. A unit with no configured selector uses
        /// <see cref="DefaultLexicalFormSelector"/>.
        /// </summary>
        public IReadOnlyDictionary<string, ILexicalFormSelector> TimeUnitFormSelectors => _timeUnitFormSelectorsPublic;

        /// <summary>
        /// Gets the configured per-hour word replacements (e.g. "midnight" for hour 0, "noon" for
        /// hour 12), applied by Convert(TimeOnly)/Convert(DateTime) when their
        /// <c>replaceSpecialHours</c> argument is <see langword="true"/>.
        /// </summary>
        public IReadOnlyList<SpecialHourRule> SpecialHours => [.. _specialHours.Values.OrderBy(r => r.Hour)];

        /// <summary>Gets the immutable idiomatic clock-time configuration snapshot.</summary>
        public ClockTimeFormatOptions? ClockTime => _clockTime == null ? null : new ClockTimeFormatOptions
        {
            Step = _clockTime.Step,
            HourCycle = _clockTime.HourCycle,
            Rules = _clockTime.Rules.ToArray(),
        };

        /// <summary>
        /// Gets only the explicitly configured <see cref="LexicalFormSet"/> overrides per time
        /// unit — i.e. the units for which an override was actually supplied, unlike the effective
        /// <see cref="TimeUnitForms"/>. Used by <c>NumberToStringConverterOptions(NumberToStringConverter)</c>
        /// so cloning and then narrowing <see cref="TimeUnits"/> never resurrects a synthesized
        /// default form set for a unit that was removed from the clone.
        /// </summary>
        internal IReadOnlyDictionary<string, LexicalFormSet> TimeUnitFormOverrides => _timeUnitFormOverrides;

        /// <summary>
        /// Gets only the explicitly configured <see cref="ILexicalFormSelector"/> overrides per
        /// time unit — i.e. the units for which a selector override was actually supplied, unlike
        /// the effective <see cref="TimeUnitFormSelectors"/>. Used by
        /// <c>NumberToStringConverterOptions(NumberToStringConverter)</c> so cloning and then
        /// narrowing <see cref="TimeUnits"/> never resurrects a default-selector entry for a unit
        /// that was removed from the clone.
        /// </summary>
        internal IReadOnlyDictionary<string, ILexicalFormSelector> TimeUnitFormSelectorOverrides => _timeUnitFormSelectorOverrides;

        /// <summary>Gets the date pattern string (tokens: {month}, {ordinal-day}, {cardinal-day}, {year}).</summary>
        public string? DatePattern => _datePattern;

        /// <summary>Gets the special string for day 1 in {ordinal-day} (e.g. "first" override).</summary>
        public string? DateFirstDay => _dateFirstDay;

        /// <summary>Gets the special string for day 1 in {cardinal-day} (e.g. "premier" in French, "ersten" in German).</summary>
        public string? DateFirstCardinalDay => _dateFirstCardinalDay;

        /// <summary>Gets the connector inserted between date and time in DateTime conversion.</summary>
        public string? DateTimeConnector => _dateTimeConnector;

        /// <summary>Gets whether declarative XML or programmatic ordinal rules provide a fallback pipeline.</summary>
        private bool HasDeclarativeOrdinalSupport =>
            OrdinalSuffix != null || OrdinalPrefix != null
            || OrdinalExceptions.Count > 0
            || OrdinalWordRules.Count > 0
            || OrdinalVariants.Count > 0;

        /// <inheritdoc/>
        public bool SupportsOrdinals =>
            HasDeclarativeOrdinalSupport || LanguageSpecifics is IOrdinalLanguageSpecifics;

        /// <summary>Resolved scale-noun forms and selectors, keyed by scale index; empty when none is configured.</summary>
        private readonly ImmutableDictionary<int, ScaleFormDefinition> _scaleForms;
        /// <summary>Public read-only view of the effective scale forms.</summary>
        private readonly ImmutableDictionary<int, LexicalFormSet> _scaleFormsPublic;
        /// <summary>Public read-only view of the effective scale form selectors.</summary>
        private readonly ImmutableDictionary<int, ILexicalFormSelector> _scaleFormSelectorsPublic;
        /// <summary>Only the explicitly configured scale forms (no synthesized singular/plural).</summary>
        private readonly ImmutableDictionary<int, LexicalFormSet> _scaleFormOverrides;
        /// <summary>Only the explicitly configured scale form selectors (no default filled in).</summary>
        private readonly ImmutableDictionary<int, ILexicalFormSelector> _scaleFormSelectorOverrides;
        /// <summary>Canonical variants forced on the multiplier by the forms of the exact scales; the public view.</summary>
        private readonly ImmutableDictionary<int, IReadOnlyDictionary<string, ForcedVariantSet>> _scaleFormMultiplierForcedVariants;
        /// <summary>
        /// Whether a scale form (any generated one, or an exact one with forced variants) can force variants on its
        /// multiplier, so that the conversions collect the shielded groups (see <see cref="NewShieldedGroups"/>).
        /// </summary>
        private readonly bool _scaleFormsMayForceVariants;
        /// <summary>Validated multiplier/scale junctions of the exact scales; empty when none is configured.</summary>
        private readonly ImmutableDictionary<int, string> _scaleFormMultiplierSeparators;
        /// <summary>Validated generated scale forms by suffix index (forced variants canonicalized); the public view.</summary>
        private readonly ImmutableDictionary<int, GeneratedScaleForm> _generatedScaleForms;
        /// <summary>The same entries indexed by suffix index for the conversion path; empty when none is configured.</summary>
        private readonly GeneratedScaleForm?[] _generatedScaleFormBySuffix;
        /// <summary>The variant query of the language defaults, overlaid by the multiplier variants of a generated form.</summary>
        private readonly IReadOnlyDictionary<string, string> _defaultVariantQuery;
        /// <summary>Base ordinal-only replacements, validated and snapshotted at construction.</summary>
        private readonly ImmutableArray<ReplacementRule> _ordinalReplacements;
        /// <summary>Ordinal stem rules validated and sorted once at construction, longest ending first.</summary>
        private readonly ImmutableArray<OrdinalStemRule> _ordinalStemRules;
        private readonly ImmutableDictionary<string, string> _replacementLookup;
        private readonly ImmutableArray<ReplacementRule> _substringReplacements;
        private readonly ImmutableArray<ReplacementRule> _valueFilteredGlobalReplacements;
        private readonly ImmutableArray<ReplacementRule> _scaleReplacements;
        private readonly bool _hasScaleSpecificVariantRules;
        private readonly ImmutableArray<VariantRule> _sortedVariantRules;
        private readonly ImmutableDictionary<string, VariantDimension> _dimensionIndex;
        private readonly Func<string, string>? _rawAdjustFunction;
        private readonly string? _groupConnector;
        private readonly long _groupConnectorThreshold;
        private readonly string? _intraGroupConnector;
        private readonly long _intraGroupConnectorThreshold;
        private readonly string? _scaleConnector;
        private readonly long _scaleConnectorThreshold;
        /// <summary>The contextual scale connector, or <see langword="null"/> (see <see cref="ScaleConnectorRules"/>).</summary>
        private readonly ScaleConnectorRules? _scaleConnectorRules;
        private readonly string? _finalComponentConnector;
        /// <summary>The inter-group connector before the last non-zero group, or <see langword="null"/> (see <see cref="FinalGroupConnector"/>).</summary>
        private readonly string? _finalGroupConnector;
        /// <summary>The multiplier text of an internal zero group, or <see langword="null"/> (see <see cref="InternalZeroGroupString"/>).</summary>
        private readonly string? _internalZeroGroupString;
        /// <summary>The canonicalized variants forced on currency numerals (see <see cref="CurrencyForcedVariants"/>).</summary>
        private readonly ForcedVariantSet _currencyForcedVariants;
        /// <summary>The currency numeral/noun connector after a terminal scale, or <see langword="null"/> (see <see cref="CurrencyTerminalScaleConnector"/>).</summary>
        private readonly string? _currencyTerminalScaleConnector;
        /// <summary>The scales taking <see cref="_currencyTerminalScaleConnector"/>, or <see langword="null"/>.</summary>
        private readonly IntRange<long>? _currencyTerminalScales;
        /// <summary>The configured currency noun connector, or <see langword="null"/> (see <see cref="CurrencyNounConnector"/>).</summary>
        private readonly CurrencyNounConnector? _currencyNounConnector;
        /// <summary>
        /// The connector actually applied: <see cref="_currencyNounConnector"/>, or the one synthesized from the legacy
        /// terminal-scale shorthand, or <see langword="null"/> for none.
        /// </summary>
        private readonly CurrencyNounConnector? _effectiveCurrencyNounConnector;
        /// <summary>The validated snapshot of the currency numeral replacements (see <see cref="CurrencyReplacements"/>).</summary>
        private readonly ImmutableArray<CurrencyReplacementRule> _currencyReplacements;
        private readonly ImmutableDictionary<int, ForcedVariantSet> _fractionForcedVariants;
        /// <summary>Lazily computed text of each pronounced decimal digit (see <see cref="DecimalDigitTexts"/>).</summary>
        private string[]? _decimalDigitTexts;
        private readonly ImmutableDictionary<string, TimeUnitDefinition> _timeUnits;
        private readonly ImmutableDictionary<int, SpecialHourRule> _specialHours;
        private readonly ClockTimeFormatOptions? _clockTime;
        private readonly ImmutableArray<CompiledClockTimeRule?> _clockRules;
        private readonly ImmutableDictionary<string, (string Singular, string Plural, string? Count1Form)> _timeUnitsPublic;
        private readonly ImmutableDictionary<string, ForcedVariantSet> _timeUnitForcedVariantsPublic;
        private readonly ImmutableDictionary<string, LexicalFormSet> _timeUnitFormsPublic;
        private readonly ImmutableDictionary<string, ILexicalFormSelector> _timeUnitFormSelectorsPublic;
        private readonly ImmutableDictionary<string, LexicalFormSet> _timeUnitFormOverrides;
        private readonly ImmutableDictionary<string, ILexicalFormSelector> _timeUnitFormSelectorOverrides;
        private readonly string? _datePattern;
        private readonly ImmutableArray<DatePatternSegment> _datePatternSegments;
        private readonly string? _dateFirstDay;
        private readonly string? _dateFirstCardinalDay;
        private readonly string? _dateTimeConnector;
        /// <summary>
        /// CultureInfo resolved at construction time for month-name lookup, or <see langword="null"/>
        /// when <see cref="LanguageIdentifier"/> does not map to a known system culture.
        /// </summary>
        private readonly CultureInfo? _dateCulture;

        /// <summary>
        /// Culture names reported by the underlying OS/ICU at class load time.
        /// Used by <see cref="TryGetDateCultureInfo"/> to distinguish real cultures from
        /// synthetic ones that ICU can create for arbitrary identifier strings.
        /// </summary>
        private static readonly HashSet<string> _knownCultureNames =
            CultureInfo.GetCultures(CultureTypes.AllCultures)
                .Select(c => c.Name)
                .Where(name => !string.IsNullOrEmpty(name))
                .ToHashSet(StringComparer.OrdinalIgnoreCase);

        /// <summary>
        /// The raw adjust function before composition with <see cref="LanguageSpecifics"/>.
        /// Used by <see cref="NumberToStringConverterOptions"/> for round-trip cloning.
        /// </summary>
        internal Func<string, string>? RawAdjustFunction => _rawAdjustFunction;

        /// <summary>
        /// Specifies when a <see cref="TriggerRule"/> fires in the conversion pipeline.
        /// </summary>
        public enum TriggerAt
        {
            /// <summary>Fires on the digit-only text of a group, before the scale name is appended.</summary>
            Group,
            /// <summary>Fires on the digit+scale text of a group, after per-group Replacements are applied.</summary>
            GroupWithScale,
            /// <summary>Fires on the fully assembled text, after global Replacements and Variants, before FinalizeWriting.</summary>
            End,
        }

        /// <summary>
        /// Default timeout applied to compiled trigger regular expressions to prevent
        /// catastrophic-backtracking patterns from consuming unbounded CPU.
        /// </summary>
        public static TimeSpan RegexTimeout { get; set; } = TimeSpan.FromSeconds(1);

        /// <summary>
        /// A compiled text-replacement rule inside a <see cref="TriggerRule"/>.
        /// When the trigger fires, the most specific matching variant form is selected and
        /// applied exactly once; <see cref="DefaultTo"/> is used when nothing matches.
        /// </summary>
        public sealed class TriggerReplace
        {
            /// <summary>Initializes a new <see cref="TriggerReplace"/>.</summary>
            public TriggerReplace(
                string from,
                bool isRegex,
                IReadOnlyList<TriggerReplacementForm> forms,
                string? defaultTo)
            {
                if (string.IsNullOrEmpty(from))
                    throw new ArgumentException(
                        "Trigger source pattern must not be null or empty.", nameof(from));
                if (forms is null)
                    throw new ArgumentNullException(nameof(forms),
                        "Trigger forms collection must not be null (use an empty list when no variant forms are needed).");
                foreach (var form in forms)
                {
                    if (form.Constraints is null)
                        throw new ArgumentException(
                            "Each trigger form's Constraints must not be null.", nameof(forms));
                    if (form.To is null)
                        throw new ArgumentException(
                            "Each trigger form's To value must not be null.", nameof(forms));
                }

                From = from;
                IsRegex = isRegex;
                if (isRegex)
                {
                    try
                    {
                        CompiledRegex = new Regex(from, RegexOptions.Compiled, RegexTimeout);
                    }
                    catch (ArgumentException ex)
                    {
                        throw new ArgumentException(
                            $"Trigger pattern '{from}' is not a valid regular expression: {ex.Message}", nameof(from), ex);
                    }
                }
                Forms = forms.ToImmutableArray();
                DefaultTo = defaultTo;
            }
            /// <summary>Gets the text or regex pattern to match.</summary>
            public string From { get; }
            /// <summary>Gets whether <see cref="From"/> is a .NET regular expression.</summary>
            public bool IsRegex { get; }
            /// <summary>Gets the pre-compiled regex when <see cref="IsRegex"/> is <see langword="true"/>; otherwise <see langword="null"/>.</summary>
            public Regex? CompiledRegex { get; }
            /// <summary>
            /// Gets the variant-specific forms. Declaration order has no selection semantics;
            /// specificity wins first and <see cref="TriggerReplacementForm.Priority"/> breaks lower-ranked ties.
            /// </summary>
            public IReadOnlyList<TriggerReplacementForm> Forms { get; }
            /// <summary>Gets the unconditional default replacement used when no variant form matches.</summary>
            public string? DefaultTo { get; }
        }

        /// <summary>Represents one conditional replacement form in a trigger.</summary>
        public sealed class TriggerReplacementForm
        {
            /// <summary>Initializes a conditional trigger replacement form.</summary>
            public TriggerReplacementForm(IReadOnlyDictionary<string, string> constraints, string to, int priority = 0)
            {
                if (constraints is null)
                    throw new ArgumentException("Trigger form constraints must not be null.", nameof(constraints));
                if (to is null)
                    throw new ArgumentException("Trigger form replacement text must not be null.", nameof(to));
                Constraints = constraints.ToImmutableDictionary(StringComparer.OrdinalIgnoreCase);
                To = to;
                Priority = priority;
                NormalizedConstraints = new VariantConstraintSet(Constraints);
            }

            /// <summary>Gets the required variant values.</summary>
            public IReadOnlyDictionary<string, string> Constraints { get; }
            /// <summary>Gets the replacement text.</summary>
            public string To { get; }
            /// <summary>Gets explicit precedence; higher values win after specificity.</summary>
            public int Priority { get; }
            /// <summary>Gets constraints normalized by the owning converter.</summary>
            internal VariantConstraintSet NormalizedConstraints { get; set; }
        }

        /// <summary>
        /// A trigger that fires at a specific position in the conversion pipeline and applies
        /// one or more text replacements, each optionally variant-conditioned.
        /// </summary>
        public sealed class TriggerRule
        {
            /// <summary>Initializes a new <see cref="TriggerRule"/>.</summary>
            public TriggerRule(TriggerAt executeAt, int[]? groupIndices, IReadOnlyList<TriggerReplace> replaces)
            {
                if (replaces is null)
                    throw new ArgumentNullException(nameof(replaces),
                        "TriggerRule replaces collection must not be null (use an empty list when no replacements are needed).");
                if (groupIndices is not null)
                {
                    foreach (int idx in groupIndices)
                        if (idx < 0)
                            throw new ArgumentException(
                                $"All group indices must be non-negative; found {idx}.", nameof(groupIndices));
                }
                ExecuteAt = executeAt;
                _groupIndices = groupIndices?.ToImmutableArray();
                Replaces = replaces.ToImmutableArray();
            }
            private readonly ImmutableArray<int>? _groupIndices;
            /// <summary>Gets when this trigger fires.</summary>
            public TriggerAt ExecuteAt { get; }
            /// <summary>Gets the group indices this trigger is restricted to, or <see langword="null"/> for all groups.</summary>
            public int[]? GroupIndices => _groupIndices?.ToArray();
            /// <summary>Gets the replacement rules applied when this trigger fires.</summary>
            public IReadOnlyList<TriggerReplace> Replaces { get; }
            /// <summary>Returns <see langword="true"/> when this trigger applies to the given group index.</summary>
            internal bool AppliesToGroup(int? groupIndex) =>
                !_groupIndices.HasValue ||
                (groupIndex.HasValue && _groupIndices.Value.Contains(groupIndex.Value));
        }

        /// <summary>
        /// Converts an integer to its string representation.
        /// </summary>
        public string Convert(int number) => Convert((BigInteger)number);

        /// <summary>
        /// Converts a long integer to its string representation.
        /// </summary>
        public string Convert(long number) => Convert((BigInteger)number);

        /// <summary>
        /// Converts an integer to its string representation, applying the specified variant parameters.
        /// </summary>
        /// <param name="number">The value to convert.</param>
        /// <param name="variants">Zero or more <c>"dimension=value"</c> strings.</param>
        /// <returns>The formatted number with the requested variants applied.</returns>
        public string Convert(int number, params string[] variants) => Convert((BigInteger)number, variants);

        /// <summary>
        /// Converts a long integer to its string representation, applying the specified variant parameters.
        /// </summary>
        /// <param name="number">The value to convert.</param>
        /// <param name="variants">Zero or more <c>"dimension=value"</c> strings.</param>
        /// <returns>The formatted number with the requested variants applied.</returns>
        public string Convert(long number, params string[] variants) => Convert((BigInteger)number, variants);

        /// <inheritdoc cref="INumberToStringConverter.Convert(int, int, string[])"/>
        public string Convert(int number, int significantDigits, params string[] variants)
            => Convert((BigInteger)number, significantDigits, variants);

        /// <inheritdoc cref="INumberToStringConverter.Convert(long, int, string[])"/>
        public string Convert(long number, int significantDigits, params string[] variants)
            => Convert((BigInteger)number, significantDigits, variants);

        /// <summary>
        /// Converts a decimal number to its string representation.
        /// </summary>
        public string Convert(decimal number) => Convert(number, -1, null, []);

        /// <summary>
        /// Converts a decimal number to its string representation, applying the specified
        /// morphological variant parameters.
        /// </summary>
        public string Convert(decimal number, params string[] variants)
            => Convert(number, -1, null, variants);

        /// <summary>
        /// Converts a decimal number to its string representation with a mandatory number of
        /// decimal digits, applying optional variant parameters.
        /// </summary>
        /// <param name="number">The value to convert.</param>
        /// <param name="mandatoryDecimalDigits">
        /// Negative: show the decimal part as-is. Zero: suppress the decimal part entirely.
        /// Positive: round to N decimal places and always show exactly N digits (zero-padded).
        /// </param>
        /// <param name="variants">Zero or more <c>"dimension=value"</c> strings.</param>
        public string Convert(decimal number, int mandatoryDecimalDigits, params string[] variants)
            => Convert(number, mandatoryDecimalDigits, null, variants);

        /// <summary>
        /// Converts a decimal number to its string representation with a mandatory number of
        /// decimal digits, custom decimal formatting options, and optional variant parameters.
        /// </summary>
        /// <param name="number">The value to convert.</param>
        /// <param name="mandatoryDecimalDigits">
        /// Negative: show the decimal part as-is. Zero: suppress the decimal part entirely.
        /// Positive: round to N decimal places and always show exactly N digits (zero-padded).
        /// </param>
        /// <param name="options">
        /// Optional overrides for the decimal separator word, the denomination suffix, zero-decimal suppression and
        /// the reading mode of the decimal part. When <see langword="null"/>, the language defaults apply.
        /// </param>
        /// <param name="variants">Zero or more <c>"dimension=value"</c> strings.</param>
        /// <exception cref="NotSupportedException">
        /// The reading mode cannot read the decimal part in this language (see <see cref="DecimalReadingMode"/>).
        /// </exception>
        public string Convert(decimal number, int mandatoryDecimalDigits, DecimalFormatOptions? options, params string[] variants)
        {
            if (mandatoryDecimalDigits > 28)
                throw new ArgumentOutOfRangeException(nameof(mandatoryDecimalDigits),
                    $"mandatoryDecimalDigits must be between 0 and 28 (the maximum decimal precision); got {mandatoryDecimalDigits}.");

            bool isNegative = number < 0;
            // Avoid unary negation of decimal.MinValue by using decimal.Negate.
            if (isNegative) number = decimal.Negate(number);

            if (mandatoryDecimalDigits >= 0)
                number = decimal.Round(number, mandatoryDecimalDigits, MidpointRounding.AwayFromZero);

            decimal integerPart = decimal.Truncate(number);
            decimal fraction = number - integerPart;

            if (MaxNumber.HasValue && (BigInteger)integerPart > MaxNumber.Value)
                throw new ArgumentOutOfRangeException(nameof(number), $"The integer part exceeds the maximum supported number ({MaxNumber.Value}).");

            DecimalReadingMode mode = options?.ReadingMode ?? DecimalReadingMode.LanguageDefault;
            if (!Enum.IsDefined(mode))
                throw new ArgumentOutOfRangeException(nameof(options), $"Unknown decimal reading mode {mode}.");

            BigInteger integerBig = (BigInteger)integerPart;
            string integerText = BuildCardinalFragment(integerBig, variants);

            string digits = fraction != 0
                ? fraction.ToString(System.Globalization.CultureInfo.InvariantCulture).Split('.')[1]
                : string.Empty;

            if (mandatoryDecimalDigits > 0 && digits.Length < mandatoryDecimalDigits)
                digits = digits.PadRight(mandatoryDecimalDigits, '0');

            bool isZeroDecimal = digits.Length == 0 || BigInteger.Parse(digits) == 0;
            if (isZeroDecimal && (options?.OmitZeroDecimals ?? false))
                digits = string.Empty;

            string text;
            if (digits.Length == 0)
                text = integerText;
            else if (options?.DecimalSuffix is { } callerSuffix)
                // A caller suffix takes precedence over every reading mode (NTS-30A keeps its contract).
                text = AppendDecimalSeparatorWord(integerText, integerBig, options)
                    + BuildNamedDecimalFraction(digits, callerSuffix, usingConfiguredSuffix: false, variants);
            else
                text = mode switch
                {
                    DecimalReadingMode.DigitByDigit => AppendDecimalSeparatorWord(integerText, integerBig, options) + BuildDecimalDigits(digits),
                    DecimalReadingMode.MathematicalFraction => BuildMixedDecimalFraction(integerText, integerBig, digits, isZeroDecimal, variants),
                    _ => BuildLanguageDefaultDecimal(integerText, integerBig, digits, options, variants),
                };

            return FinalizePhrase(ApplyRawAdjustment(text.Trim()), isNegative);
        }

        /// <summary>
        /// Appends the decimal separator word (pluralized against the integer part) after the integer part, followed
        /// by the word separator that precedes the decimal part.
        /// </summary>
        /// <param name="integerText">The rendered integer part.</param>
        /// <param name="integerPart">The integer part, as the plural proxy of the separator word.</param>
        /// <param name="options">The caller options, whose <see cref="DecimalFormatOptions.DecimalSeparator"/> overrides the language word.</param>
        /// <returns>The integer part followed by the separator word and a word separator.</returns>
        private string AppendDecimalSeparatorWord(string integerText, BigInteger integerPart, DecimalFormatOptions? options)
        {
            string separatorWord = options?.DecimalSeparator ?? DecimalSeparator;
            // Use BigInteger to avoid long overflow when the integer part exceeds long.MaxValue.
            long separatorPluralProxy = BigInteger.Abs(integerPart) <= 1 ? (long)integerPart : 2L;
            return integerText + Separator + separatorWord.ToPlural(separatorPluralProxy) + Separator;
        }

        /// <summary>
        /// Reads the decimal digits as one numerator followed by a denominator suffix (<c>cinq centièmes</c>).
        /// </summary>
        /// <param name="digits">The decimal digits; their count is the power of ten of the denominator.</param>
        /// <param name="suffix">The denominator suffix, whose <c>"(s)"</c> marker is pluralized against the numerator.</param>
        /// <param name="usingConfiguredSuffix">
        /// <see langword="true"/> for the configured <c>&lt;Fraction&gt;</c>, whose forced variants then apply;
        /// <see langword="false"/> for a caller-supplied literal suffix.
        /// </param>
        /// <param name="variants">Caller variants.</param>
        /// <returns>The numerator and its suffix.</returns>
        private string BuildNamedDecimalFraction(string digits, string suffix, bool usingConfiguredSuffix, string[] variants)
        {
            BigInteger numerator = BigInteger.Parse(digits);
            // ForcedVariants belong to the configured fraction term, not to a caller-supplied literal suffix.
            var query = usingConfiguredSuffix && _fractionForcedVariants.TryGetValue(digits.Length, out var forced)
                ? forced.Overlay(BuildVariantQuery(variants))
                : BuildVariantQuery(variants);
            // The numerator is a sub-expression; do not check MaxNumber for it.
            string numeratorText = BuildCardinalFragment(numerator, query);
            // Use BigInteger to avoid long overflow when fractional digits exceed 18.
            long pluralProxy = numerator <= 1 ? (long)numerator : 2L;
            return numeratorText + Separator + suffix.ToPlural(pluralProxy);
        }

        /// <summary>
        /// Reads every decimal digit: a 0 is the standalone <see cref="Zero"/> (the level-1 digit 0 is an empty
        /// cardinal position), 1–9 their standalone cardinals (NTS-30A).
        /// </summary>
        /// <param name="digits">The decimal digits.</param>
        /// <returns>The digits, each followed by the word separator.</returns>
        private string BuildDecimalDigits(string digits)
        {
            string[] digitTexts = DecimalDigitTexts;
            var builder = new StringBuilder();
            foreach (char c in digits)
                builder.Append(digitTexts[c - '0']).Append(Separator);
            return builder.ToString();
        }

        /// <summary>
        /// Gets the text of each pronounced decimal digit, computed once: the configured
        /// <see cref="DecimalDigitForms"/> entry when there is one, otherwise <see cref="Zero"/> for 0 and the standalone
        /// cardinal fragment of 1–9. The fragment is not the level-1 table text, which is a composition form where an
        /// exception gives the standalone one (FR <c>et un</c> → <c>un</c>, HU <c>két</c> → <c>kettő</c>). These are
        /// fragments: the language finalizer runs once, on the complete phrase, never on a digit.
        /// </summary>
        private string[] DecimalDigitTexts
        {
            get
            {
                // A concurrent first access computes the same array twice; the assignment is atomic.
                return _decimalDigitTexts ??= [.. Enumerable.Range(0, 10)
                    .Select(d => DecimalDigitForms.TryGetValue(d, out var form)
                        ? form
                        : d == 0 ? Zero : BuildCardinalFragment(d, BuildVariantQuery([])))];
            }
        }

        /// <summary>
        /// Reads the decimal part as the language decides: the configured fraction for the digit count, otherwise the
        /// digits when <see cref="DecimalDigitByDigitMaxDigits"/> allows that many.
        /// </summary>
        /// <param name="integerText">The rendered integer part.</param>
        /// <param name="integerPart">The integer part.</param>
        /// <param name="digits">The decimal digits.</param>
        /// <param name="options">The caller options.</param>
        /// <param name="variants">Caller variants.</param>
        /// <returns>The integer part, the decimal separator word and the decimal part.</returns>
        /// <exception cref="NotSupportedException">No fraction is configured and the digit count exceeds the fallback limit.</exception>
        private string BuildLanguageDefaultDecimal(string integerText, BigInteger integerPart, string digits, DecimalFormatOptions? options, string[] variants)
        {
            if (Fractions.TryGetValue(digits.Length, out var configuredSuffix))
                return AppendDecimalSeparatorWord(integerText, integerPart, options)
                    + BuildNamedDecimalFraction(digits, configuredSuffix, usingConfiguredSuffix: true, variants);
            if (DecimalDigitByDigitMaxDigits is int limit && digits.Length > limit)
                throw new NotSupportedException(
                    $"[{LanguageIdentifier}] {digits.Length} decimal digits have no configured fraction and exceed the digit-by-digit limit ({limit}).");
            return AppendDecimalSeparatorWord(integerText, integerPart, options) + BuildDecimalDigits(digits);
        }

        /// <summary>
        /// Reads the decimal part as a mathematical fraction: the named fraction alone for a zero integer part, joined
        /// to a non-zero integer part by <see cref="MixedFractionSeparator"/>. A zero decimal part is not read.
        /// </summary>
        /// <param name="integerText">The rendered integer part.</param>
        /// <param name="integerPart">The integer part.</param>
        /// <param name="digits">The decimal digits.</param>
        /// <param name="isZeroDecimal">Whether the decimal digits are all zeros.</param>
        /// <param name="variants">Caller variants.</param>
        /// <returns>The mixed number.</returns>
        /// <exception cref="NotSupportedException">
        /// No fraction is configured for the digit count, or the integer part is not zero and the language declares no
        /// mixed-number connector.
        /// </exception>
        private string BuildMixedDecimalFraction(string integerText, BigInteger integerPart, string digits, bool isZeroDecimal, string[] variants)
        {
            // "deux et zéro dix-millième" is not a form: a zero fraction leaves the integer part alone.
            if (isZeroDecimal)
                return integerText;
            if (!Fractions.TryGetValue(digits.Length, out var configuredSuffix))
                throw new NotSupportedException(
                    $"[{LanguageIdentifier}] No named fraction is configured for {digits.Length} decimal digits.");
            string fractionText = BuildNamedDecimalFraction(digits, configuredSuffix, usingConfiguredSuffix: true, variants);
            if (integerPart.IsZero)
                return fractionText;
            if (MixedFractionSeparator == null)
                throw new NotSupportedException(
                    $"[{LanguageIdentifier}] No mixed-number connector is configured to join an integer part to a fraction.");
            return integerText + Separator + MixedFractionSeparator + Separator + fractionText;
        }

        /// <summary>
        /// Converts a rational <see cref="Number"/> to its string representation.
        /// </summary>
        /// <param name="number">The rational number to convert.</param>
        /// <returns>The string representation of the specified number.</returns>
        public string Convert(Number number)
        {
            if (number.Denominator.IsOne)
            {
                return Convert(number.Numerator);
            }

            bool isNegative = number.Numerator.Sign < 0;
            Number absoluteValue = Number.Abs(number);

            string final = BuildFractionText(
                absoluteValue.Numerator,
                absoluteValue.Denominator,
                allowFractionNames: false);

            return FinalizePhrase(ApplyRawAdjustment(final.Trim()), isNegative);
        }

        /// <inheritdoc cref="INumberToStringConverter.Convert(double)"/>
        public string Convert(double number) => Convert(number, []);

        /// <inheritdoc cref="INumberToStringConverter.Convert(double, string[])"/>
        public string Convert(double number, params string[] variants)
        {
            if (double.IsNaN(number) || double.IsInfinity(number))
                throw new ArgumentException($"Cannot convert non-finite value '{number}' to a number in words.", nameof(number));

            if (decimal.TryParse(
                    number.ToString("R", System.Globalization.CultureInfo.InvariantCulture),
                    System.Globalization.NumberStyles.Any,
                    System.Globalization.CultureInfo.InvariantCulture,
                    out decimal d))
                return Convert(d, variants);

            // The value is finite but outside the decimal range.
            // Silent truncation of the fractional part would silently change the value semantics,
            // so we throw rather than produce an integer approximation.
            throw new ArgumentOutOfRangeException(nameof(number),
                $"The value '{number}' is outside the supported decimal range and cannot be converted exactly. " +
                "Use a BigInteger overload for integer-only conversion of large values.");
        }

        /// <inheritdoc cref="INumberToStringConverter.Convert(float)"/>
        public string Convert(float number) => Convert((double)number, []);

        /// <inheritdoc cref="INumberToStringConverter.Convert(float, string[])"/>
        public string Convert(float number, params string[] variants)
            => Convert((double)number, variants);

        /// <summary>
        /// Converts a BigInteger to its string representation using the default variant
        /// (the first declared value of each dimension).
        /// </summary>
        /// <exception cref="ArgumentOutOfRangeException">
        /// Thrown when <paramref name="number"/> exceeds <see cref="MaxNumber"/>.
        /// </exception>
        public string Convert(BigInteger number) => Convert(number, []);

        /// <summary>
        /// Converts <paramref name="number"/> rounded to <paramref name="significantDigits"/> most significant
        /// digits into its string representation, applying optional variant parameters.
        /// Uses standard rounding (≥ 5 rounds up). For example, 123456789 with 3 significant digits
        /// rounds to 123000000 before conversion.
        /// </summary>
        /// <param name="number">The value to convert.</param>
        /// <param name="significantDigits">Number of significant digits to keep. Must be ≥ 1.</param>
        /// <param name="variants">Zero or more <c>"dimension=value"</c> strings.</param>
        /// <returns>The formatted rounded number with variants applied.</returns>
        public string Convert(BigInteger number, int significantDigits, params string[] variants)
            => Convert(MathEx.RoundToSignificantDigits(number, significantDigits), variants);

        /// <summary>
        /// Converts a BigInteger to its string representation, applying the specified morphological
        /// variant parameters.
        /// When no parameters are supplied, the first declared value of each dimension is used as default.
        /// </summary>
        /// <remarks>
        /// <para>The full transformation pipeline (in order):</para>
        /// <list type="number">
        ///   <item><description>
        ///     Per scale-group: <c>TriggerAt.Group</c> triggers → scale-specific replacements
        ///     and exact/substring global replacements → scale-specific variant rules
        ///     → <c>TriggerAt.GroupWithScale</c> triggers.
        ///   </description></item>
        ///   <item><description>
        ///     Final combined pass: value-filtered global replacements → exact/substring global replacements.
        ///   </description></item>
        ///   <item><description>All non-scale variant rules, applied in ascending specificity order.</description></item>
        ///   <item><description>
        ///     User adjust function (<see cref="NumberToStringConverterOptions.AdjustFunction"/>), which sees the
        ///     inflected text (NTS-43).
        ///   </description></item>
        ///   <item><description><c>TriggerAt.End</c> triggers, which see the adjusted text.</description></item>
        ///   <item><description><see cref="INumberToStringLanguageSpecifics.FinalizeWriting"/> (language finalization).</description></item>
        ///   <item><description>Minus prefix when the input is negative.</description></item>
        /// </list>
        /// </remarks>
        /// <param name="number">The value to convert.</param>
        /// <param name="variants">
        /// Zero or more <c>"dimension=value"</c> strings. Unrecognised dimensions fall back silently.
        /// </param>
        /// <returns>The formatted number with variants applied.</returns>
        /// <exception cref="ArgumentOutOfRangeException">
        /// Thrown when the absolute value of <paramref name="number"/> exceeds <see cref="MaxNumber"/>.
        /// </exception>
        public string Convert(BigInteger number, params string[] variants)
        {
            if (MaxNumber.HasValue && BigInteger.Abs(number) > MaxNumber.Value)
                throw new ArgumentOutOfRangeException(nameof(number), $"The value exceeds the maximum supported number ({MaxNumber.Value}).");

            return ConvertCardinalUnchecked(number, variants);
        }

        /// <summary>
        /// Runs the full cardinal conversion pipeline without applying the <see cref="MaxNumber"/> guard.
        /// Used internally for sub-expressions (fractional numerators, currency subunits) that are
        /// components of a composite conversion rather than independent top-level values.
        /// </summary>
        private string ConvertCardinalUnchecked(BigInteger number, string[] variants)
        {
            bool isNegative = number.Sign == -1;
            BigInteger abs = isNegative ? BigInteger.Abs(number) : number;

            var query = BuildVariantQuery(variants);
            // Zero goes through the same post-processing pipeline as non-zero values so that
            // variant rules, end triggers, and language finalization can be applied to "zero".
            var shielded = NewShieldedGroups();
            string raw = abs == BigInteger.Zero ? Zero : ConvertRaw(abs, query, shielded);
            raw = ApplyCardinalPostProcessing(raw, abs, query, shielded);
            string final = LanguageSpecifics.FinalizeWriting(LanguageIdentifier, raw);

            return isNegative ? Minus.Replace("*", final) : final;
        }

        /// <summary>
        /// Builds a cardinal fragment through its morphology, adjustment, and end-trigger pipeline
        /// (see <see cref="ApplyCardinalPostProcessing"/>), but without language finalization or an outer sign.
        /// </summary>
        /// <param name="number">The non-negative numeric value to render.</param>
        /// <param name="variants">The morphological variants to apply to the fragment.</param>
        /// <returns>An unfinalized cardinal fragment.</returns>
        private string BuildCardinalFragment(BigInteger number, string[] variants)
            => BuildCardinalFragment(number, BuildVariantQuery(variants));

        /// <summary>
        /// Builds a cardinal fragment from an already-resolved variant query. Used by constituents
        /// (time units, currency units/subunits, fraction terms) that overlay a constituent-local
        /// <see cref="ForcedVariantSet"/> on top of the caller's query before rendering their own
        /// fragment. Same variant-rule/raw-adjustment/end-trigger pipeline as the
        /// <see cref="BuildCardinalFragment(BigInteger, string[])"/> overload; never applies language
        /// finalization or a sign (see the "single finalization" invariant on <see cref="FinalizePhrase"/>).
        /// </summary>
        /// <param name="number">The non-negative numeric value to render.</param>
        /// <param name="query">The already-resolved dimension → value variant query.</param>
        /// <returns>An unfinalized cardinal fragment.</returns>
        private string BuildCardinalFragment(BigInteger number, IReadOnlyDictionary<string, string> query)
        {
            if (number.Sign < 0)
                throw new ArgumentOutOfRangeException(nameof(number), "Cardinal fragments must be non-negative.");

            var shielded = NewShieldedGroups();
            string raw = number.IsZero ? Zero : ConvertRaw(number, query, shielded);
            return ApplyCardinalPostProcessing(raw, number, query, shielded);
        }

        /// <summary>
        /// Runs the whole-number passes of a cardinal (top-level value or fragment) on its raw text, in the order
        /// shared with the ordinal and multiplicative pipelines (NTS-43): the non-scale variant rules, then the
        /// user's raw adjustment, then the <c>TriggerAt.End</c> triggers. The morphology therefore always sees the
        /// text the configuration produced, and the adjustment sees the inflected text. The groups whose multiplier
        /// carries forced variants are shielded from both caller passes; the adjustment sees them as plain text in
        /// between (see <see cref="ApplyShielded"/>). Never applies language finalization or a sign.
        /// </summary>
        /// <param name="raw">The raw cardinal text (<see cref="ConvertRaw"/> or <see cref="Zero"/>).</param>
        /// <param name="number">The non-negative value the text spells, used by value-filtered variant rules.</param>
        /// <param name="query">The effective variant query.</param>
        /// <param name="shielded">The shielded groups collected by <see cref="ConvertRaw"/>, or <see langword="null"/>.</param>
        /// <returns>The processed, unfinalized cardinal text.</returns>
        private string ApplyCardinalPostProcessing(string raw, BigInteger number, IReadOnlyDictionary<string, string> query, List<string>? shielded)
        {
            raw = ApplyShielded(raw, shielded, text => ApplyVariantRules(text, query, (BigInteger?)number));
            raw = ApplyRawAdjustment(raw);
            return ApplyShielded(raw, shielded, text => ApplyTriggers(text, TriggerAt.End, null, query));
        }

        /// <summary>
        /// Applies language finalization and an optional outer sign to an assembled phrase.
        /// Language finalization is deliberately performed once, after all fragments have been assembled.
        /// </summary>
        /// <param name="text">The fully assembled, unfinalized phrase.</param>
        /// <param name="isNegative">Whether to apply the configured minus form to the finalized phrase.</param>
        /// <returns>The finalized public conversion result.</returns>
        private string FinalizePhrase(string text, bool isNegative = false)
        {
            string final = LanguageSpecifics.FinalizeWriting(LanguageIdentifier, text);
            return isNegative ? Minus.Replace("*", final) : final;
        }

        /// <summary>Applies the user-supplied raw adjustment without language finalization.</summary>
        /// <param name="text">The text to adjust.</param>
        /// <returns>The adjusted text, or the original text when no adjustment is configured.</returns>
        private string ApplyRawAdjustment(string text) => _rawAdjustFunction == null ? text : _rawAdjustFunction(text);

        /// <summary>
        /// Produces the raw text for a positive number without any adjustment or finalization.
        /// </summary>
        /// <param name="abs">The positive value.</param>
        /// <param name="variantQuery">The caller's effective variant query, or <see langword="null"/>.</param>
        /// <param name="shieldedGroups">
        /// When not <see langword="null"/>, receives, in assembly order, the text of every group whose
        /// scale form (exact or generated) forced variants on its multiplier, so that the whole-number passes
        /// run with the caller's query can leave it untouched (see <see cref="ApplyShielded"/>).
        /// </param>
        /// <param name="ordinalBase">
        /// Whether the text is the base an ordinal is derived from: the lowest group, which holds the last
        /// constituent, then renders its standalone digits with their <see cref="DigitType.OrdinalBaseString"/>, when
        /// configured (NTS-33). The leading groups keep their cardinal forms.
        /// </param>
        private string ConvertRaw(BigInteger abs, IReadOnlyDictionary<string, string>? variantQuery = null, List<string>? shieldedGroups = null,
            bool ordinalBase = false)
        {
            if (abs.Between(long.MinValue, long.MaxValue) && Exceptions.TryGetValue((long)abs, out var exValue))
                return exValue;

            int groupNumber = 0;
            // innerShielded: the shielded groups of a paired multiplier rendered under the caller's query, to be
            // shielded at the outer level in assembly order (null when there are none or the whole group is shielded).
            var groupsValues = new Stack<(string text, long numericValue, bool shielded, bool hasFinalConnector, List<string>? innerShielded)>();

            BigInteger remaining = abs;
            // Whether a group below the current one is non-zero: with the higher non-zero group implied by the loop
            // condition, a zero group is then internal (NTS-30, InternalZeroGroupString).
            bool lowerNonZero = false;
            while (remaining != 0)
            {
                int width = GetGroupWidth(groupNumber);
                BigInteger groupValue = _groupDivisors[Math.Min(groupNumber, _groupDivisors.Length - 1)];
                // A paired scale (NumberScale.PairedScalesFrom) takes the group above it into its multiplier.
                bool paired = Scale.PairedScalesFrom is int pairedFrom && groupNumber >= pairedFrom && ((groupNumber - pairedFrom) & 1) == 0;
                BigInteger multiplierDivisor = paired
                    ? groupValue * _groupDivisors[Math.Min(groupNumber + 1, _groupDivisors.Length - 1)]
                    : groupValue;
                var group = (long)(remaining % multiplierDivisor);
                // A whole zero group between two non-zero groups is rendered when the language configures its text
                // (Vietnamese "không nghìn"); a leading zero group never exists here and a trailing one has no lower
                // non-zero group, so neither is rendered.
                bool internalZero = group == 0 && _internalZeroGroupString != null && lowerNonZero && remaining >= multiplierDivisor;
                if (group != 0 || internalZero)
                {
                    // A group preceded by a higher non-zero group renders its leading positions with the
                    // inner forms of the digits (innerString/innerBuildString), when the tables declare any.
                    bool hasHigherGroup = remaining >= multiplierDivisor;

                    // The scale noun's form is selected once, on the caller's variants. The selected form, exact
                    // or generated, may impose variants on its multiplier: the forced values overlay the caller's, and that one
                    // query then drives the rendering of the multiplier and every local pass of the group (group
                    // triggers, the variant rules of the multiplier, the scale-scoped variant rules, the
                    // group-with-scale triggers). Without forced variants the caller's query is used, exactly as
                    // before. Resolved before the multiplier is rendered: a paired multiplier is a whole cardinal
                    // whose own groups must already see the forced values.
                    var (scaleName, multiplierVariants) = ResolveScaleWord(groupNumber, group, variantQuery);
                    bool forced = !multiplierVariants.IsEmpty;
                    var groupQuery = forced ? multiplierVariants.Overlay(variantQuery ?? _defaultVariantQuery) : variantQuery;

                    string digits;
                    bool hasFinalConnector;
                    List<string>? innerShielded = null;
                    if (internalZero)
                    {
                        // The configured text stands for the digits of the zero group: a literal, so the digit
                        // tables and the variant rules of a multiplier do not apply; the group triggers and every
                        // pass below (scale noun, scale replacements, group-with-scale triggers) do.
                        digits = ApplyTriggers(_internalZeroGroupString!, TriggerAt.Group, groupNumber, groupQuery);
                        hasFinalConnector = false;
                    }
                    else if (group < groupValue)
                    {
                        // The multiplier of a scale covered by a scoped Groups uses that table.
                        digits = ConvertGroup(GetGroupTable(groupNumber), width, group, hasHigherGroup, out hasFinalConnector,
                            ordinalBase && groupNumber == 0);
                        digits = ApplyTriggers(digits, TriggerAt.Group, groupNumber, groupQuery);
                        if (forced)
                            digits = ApplyVariantRules(digits, groupQuery!, group);
                    }
                    else
                    {
                        // A multiplier spanning both groups of a pair is a complete cardinal (kaksituhatta kolme
                        // biljoonaa), whose own phrase already places its connectors, rendered with the group's
                        // query. Its own groups may carry forced variants of a scale below the pair: they are
                        // shielded, from the multiplier's variant rules when this group is forced, otherwise from
                        // the whole-number passes (propagated in assembly order when the group is popped).
                        var nested = NewShieldedGroups();
                        digits = ConvertRaw(group, groupQuery, nested, ordinalBase && groupNumber == 0);
                        digits = ApplyTriggers(digits, TriggerAt.Group, groupNumber, groupQuery);
                        if (forced)
                            digits = ApplyShielded(digits, nested, text => ApplyVariantRules(text, groupQuery!, group));
                        else if (nested is { Count: > 0 })
                            innerShielded = nested;
                        hasFinalConnector = true;
                    }
                    // A selected scale connector keeps its historical formatting; otherwise the multiplier/scale junction
                    // applies. Decided on the whole multiplier (a paired one included), never on the rendered text.
                    string? scaleConnector = groupNumber > 0 ? SelectScaleConnector(groupNumber, group) : null;
                    string scaleJoin = scaleConnector != null
                        ? Separator + scaleConnector + Separator
                        : GetMultiplierSeparator(groupNumber);
                    // Only append the separator+scale when there is actually a scale name.
                    // If scaleName is empty (group 0 / units), appending scaleJoin would leave a
                    // dangling separator that post-hoc trimming cannot remove safely (e.g. when
                    // Separator="and", the word "thousand" ends with "and" and would be corrupted).
                    string resValue = string.IsNullOrEmpty(scaleName)
                        ? digits
                        : ScaleMultiplierPosition == ScaleMultiplierPosition.AfterScale
                            ? scaleName + scaleJoin + digits
                            : digits + scaleJoin + scaleName;
                    resValue = ApplyReplacements(resValue, groupNumber, group);
                    // The passes made with the group's query leave the forced groups of a paired multiplier untouched.
                    resValue = ApplyShielded(resValue, innerShielded, text =>
                    {
                        if (groupQuery != null && _hasScaleSpecificVariantRules)
                            text = ApplyVariantRulesForScale(text, groupQuery, groupNumber, group);
                        return ApplyTriggers(text, TriggerAt.GroupWithScale, groupNumber, groupQuery);
                    });

                    groupsValues.Push((resValue.Trim(), group, forced, hasFinalConnector, innerShielded));
                }
                lowerNonZero |= group != 0;
                remaining /= multiplierDivisor;
                groupNumber += paired ? 2 : 1;
            }

            var result = new StringBuilder();
            while (groupsValues.Count > 0)
            {
                var (text, _, shielded, _, innerShielded) = groupsValues.Pop();
                if (shielded) shieldedGroups?.Add(text);
                else if (innerShielded != null) shieldedGroups?.AddRange(innerShielded);
                result.Append(text);
                if (groupsValues.Count > 0)
                {
                    var (_, nextValue, _, nextHasFinalConnector, _) = groupsValues.Peek();
                    // The whole number is a phrase whose components are its non-zero groups: the connector precedes
                    // the last one when that group is a single component (its multiplier has no connector of its own).
                    // The final-group connector (never combined with it, rejected at load) claims the junction before
                    // the last group whatever that group holds; the other junctions keep the group connector or the
                    // separator. A paired multiplier, rendered by its own ConvertRaw, already placed its own.
                    if (_finalComponentConnector != null && groupsValues.Count == 1 && !nextHasFinalConnector)
                        result.Append(Separator).Append(_finalComponentConnector).Append(Separator);
                    else if (_finalGroupConnector != null && groupsValues.Count == 1)
                        result.Append(Separator).Append(_finalGroupConnector).Append(Separator);
                    else if (_groupConnector != null && nextValue < _groupConnectorThreshold)
                        result.Append(Separator).Append(_groupConnector).Append(Separator);
                    else
                        result.Append(GroupSeparator).Append(Separator);
                }
            }

            return ApplyReplacements(result.ToString(), numericValue: (BigInteger?)abs);
        }

        /// <summary>
        /// Selects the connector between the multiplier of a scale group and its scale noun (NTS-53): among the
        /// <see cref="ScaleConnectorRules"/> substitutions whose constraints all hold, the most specific wins, the first
        /// declared at equal specificity; otherwise the legacy <see cref="ScaleConnector"/> when the multiplier reaches
        /// <see cref="ScaleConnectorThreshold"/> (the shorthand acting as the last declared substitution); otherwise the
        /// default of <see cref="ScaleConnectorRules"/>.
        /// </summary>
        /// <param name="scale">The scale index of the group (at least 1).</param>
        /// <param name="multiplier">The value of the whole multiplier of the group, a paired multiplier included.</param>
        /// <returns>
        /// The connector, or <see langword="null"/> for none (an empty substitution or default). The legacy shorthand is
        /// returned as configured, as before NTS-53.
        /// </returns>
        private string? SelectScaleConnector(int scale, long multiplier)
        {
            var rules = _scaleConnectorRules;
            if (rules is not null)
            {
                ScaleConnectorRule? selected = null;
                foreach (var rule in rules.Substitutions)
                {
                    // Strictly greater: at equal specificity the rule declared first keeps its place.
                    if (selected is not null && rule.Specificity <= selected.Specificity) continue;
                    if (rule.Matches(scale, multiplier)) selected = rule;
                }
                if (selected is not null) return selected.Value.Length == 0 ? null : selected.Value;
            }
            if (_scaleConnector != null && multiplier >= _scaleConnectorThreshold) return _scaleConnector;
            return string.IsNullOrEmpty(rules?.Default) ? null : rules.Default;
        }

        /// <summary>
        /// Builds the full variant query by merging explicit parameters with dimension defaults.
        /// For each declared dimension not mentioned in <paramref name="variants"/>, the first
        /// declared value is inserted as the default.
        /// </summary>
        private IReadOnlyDictionary<string, string> BuildVariantQuery(string[] variants)
        {
            var query = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

            foreach (var param in variants)
            {
                if (string.IsNullOrWhiteSpace(param))
                    throw new ArgumentException($"Language '{LanguageIdentifier}': variant argument must not be null, empty, or whitespace.", nameof(variants));
                int eq = param.IndexOf('=');
                if (eq < 0)
                    throw new ArgumentException($"Language '{LanguageIdentifier}': variant argument '{param}' must use dimension=value syntax. Allowed dimensions: {string.Join(", ", VariantDimensions.Select(d => d.Name))}.", nameof(variants));
                string rawName = param[..eq].Trim();
                string value = param[(eq + 1)..].Trim();
                if (rawName.Length == 0 || value.Length == 0)
                    throw new ArgumentException($"Language '{LanguageIdentifier}': variant argument '{param}' requires a non-empty dimension and value.", nameof(variants));
                if (!_dimensionIndex.TryGetValue(rawName, out var dim))
                    throw new ArgumentException($"Language '{LanguageIdentifier}': unknown variant dimension '{rawName}'. Allowed dimensions: {string.Join(", ", VariantDimensions.Select(d => d.Name))}.", nameof(variants));
                if (!dim.Values.Contains(value, StringComparer.OrdinalIgnoreCase))
                    throw new ArgumentException($"Language '{LanguageIdentifier}': unknown value '{value}' for dimension '{dim.Name}'. Allowed values: {string.Join(", ", dim.Values)}.", nameof(variants));
                if (!query.TryAdd(dim.Name, value))
                    throw new ArgumentException($"Language '{LanguageIdentifier}': dimension '{dim.Name}' was supplied more than once (argument '{param}').", nameof(variants));
            }

            foreach (var dimension in VariantDimensions)
            {
                if (!query.ContainsKey(dimension.Name) && dimension.DefaultValue != null)
                    query[dimension.Name] = dimension.DefaultValue;
            }

            return query;
        }

        /// <summary>
        /// Applies variant rules to <paramref name="text"/> in order of ascending specificity
        /// (pre-sorted once at construction time in <see cref="_sortedVariantRules"/>).
        /// A rule matches when all its dimension constraints are satisfied by <paramref name="query"/>.
        /// Two mutually exclusive modes are supported via <paramref name="scaleGroupNumber"/>:
        /// global replacements (no <c>onScale</c>) when <see langword="null"/>, or scale-specific
        /// replacements for a single group when set (used by <see cref="ApplyVariantRulesForScale"/>).
        /// </summary>
        /// <param name="text">The already-converted text to apply variant replacements to.</param>
        /// <param name="query">The active variant dimension values (e.g. gender, case) to match rules against.</param>
        /// <param name="numericValue">
        /// The full absolute number value, used to evaluate <see cref="ReplacementRule.OnValue"/>
        /// predicates on global (no <c>onScale</c>) variant replacements. Ignored in scale mode.
        /// <see langword="null"/> suppresses <c>onValue</c> filtering (rule fires regardless).
        /// </param>
        /// <param name="scaleGroupNumber">
        /// When set, restricts matching to scale-specific replacements whose <c>onScale</c> range
        /// contains this group number (scale mode). When <see langword="null"/>, only global
        /// (non-scale) replacements are applied.
        /// </param>
        /// <param name="scaleGroupValue">
        /// The numeric value of the current group in scale mode (e.g. 1 for the thousands group
        /// in 1 000), evaluated against <see cref="ReplacementRule.OnValue"/>.
        /// </param>
        private string ApplyVariantRules(string text, IReadOnlyDictionary<string, string> query, BigInteger? numericValue = null, int? scaleGroupNumber = null, long scaleGroupValue = 0)
        {
            if (VariantRules.Count == 0 || query.Count == 0) return text;

            foreach (var rule in _sortedVariantRules)
            {
                if (!VariantRulePrecedence.Matches(rule.NormalizedConstraints, query)) continue;

                foreach (var replacement in rule.Replacements)
                {
                    if (scaleGroupNumber is int groupNumber)
                    {
                        if (replacement.OnScale is null || !replacement.OnScale.Contains(groupNumber)) continue;
                        if (replacement.OnValue is not null && !replacement.OnValue.Contains(scaleGroupValue)) continue;
                    }
                    else
                    {
                        if (_hasScaleSpecificVariantRules && replacement.OnScale is not null) continue;
                        if (replacement.OnValue is not null && (numericValue is null || !replacement.OnValue.Contains(numericValue.Value)))
                            continue;
                    }
                    text = ApplyVariantReplacement(text, replacement);
                }
            }

            return text;
        }

        /// <summary>
        /// Applies scale-specific variant replacements for <paramref name="groupNumber"/> only.
        /// Called per-group inside <see cref="ConvertRaw"/> when scale-specific variant rules exist.
        /// Thin wrapper over <see cref="ApplyVariantRules"/> in scale mode.
        /// </summary>
        /// <param name="text">The already-converted text to apply variant replacements to.</param>
        /// <param name="query">The active variant dimension values (e.g. gender, case) to match rules against.</param>
        /// <param name="groupNumber">The scale group number the replacements must target via <c>onScale</c>.</param>
        /// <param name="groupNumericValue">
        /// The numeric value of the current group (e.g. 1 for the thousands group in 1 000).
        /// Used to evaluate <see cref="ReplacementRule.OnValue"/> predicates on scale-specific
        /// variant replacements.
        /// </param>
        private string ApplyVariantRulesForScale(string text, IReadOnlyDictionary<string, string> query, int groupNumber, long groupNumericValue = 0) =>
            ApplyVariantRules(text, query, scaleGroupNumber: groupNumber, scaleGroupValue: groupNumericValue);

        /// <summary>
        /// Applies a single replacement rule to <paramref name="text"/> according to its scope.
        /// </summary>
        private static string ApplyVariantReplacement(string text, ReplacementRule replacement) =>
            replacement.Scope switch
            {
                ReplacementScope.Standalone  => text == replacement.OldValue ? replacement.NewValue : text,
                ReplacementScope.Anywhere    => text.Replace(replacement.OldValue, replacement.NewValue),
                ReplacementScope.LastWord    => ApplyLastWordReplacement(text, replacement.OldValue, replacement.NewValue),
                ReplacementScope.StartsWith  => text.StartsWith(replacement.OldValue, StringComparison.Ordinal)
                    ? replacement.NewValue + text[replacement.OldValue.Length..]
                    : text,
                ReplacementScope.EndsWith    => text.EndsWith(replacement.OldValue, StringComparison.Ordinal)
                    ? text[..^replacement.OldValue.Length] + replacement.NewValue
                    : text,
                _                            => text,
            };

        /// <summary>
        /// Applies all matching triggers for the given pipeline position to <paramref name="text"/>.
        /// A trigger matches when its <see cref="TriggerRule.ExecuteAt"/> equals <paramref name="at"/>
        /// and, if group indices are specified, <paramref name="groupIndex"/> is among them.
        /// Each Replace within a matching trigger selects the most specific form that satisfies
        /// <paramref name="query"/>, falling back to <see cref="TriggerReplace.DefaultTo"/>.
        /// </summary>
        private string ApplyTriggers(string text, TriggerAt at, int? groupIndex, IReadOnlyDictionary<string, string>? query)
        {
            if (Triggers.Count == 0) return text;

            foreach (var trigger in Triggers)
            {
                if (trigger.ExecuteAt != at) continue;
                if (!trigger.AppliesToGroup(groupIndex)) continue;

                foreach (var replace in trigger.Replaces)
                    text = ApplyTriggerReplace(text, replace, query);
            }
            return text;
        }

        /// <summary>
        /// Applies a single trigger replace to <paramref name="text"/>, selecting the most specific
        /// variant form that matches <paramref name="query"/>. Falls back to <see cref="TriggerReplace.DefaultTo"/>.
        /// Skips the replacement entirely when neither a matching form nor a default exists.
        /// </summary>
        private static string ApplyTriggerReplace(string text, TriggerReplace replace, IReadOnlyDictionary<string, string>? query)
        {
            string? bestTo = null;
            if (query != null)
            {
                TriggerReplacementForm? form = VariantRulePrecedence.SelectBestUnique(
                    replace.Forms, candidate => candidate.NormalizedConstraints, candidate => candidate.Priority,
                    query, "TriggerReplace.Forms");
                bestTo = form?.To;
            }

            string? effectiveTo = bestTo ?? replace.DefaultTo;
            if (effectiveTo == null) return text;

            if (replace.CompiledRegex != null)
            {
                try
                {
                    return replace.CompiledRegex.Replace(text, effectiveTo);
                }
                catch (RegexMatchTimeoutException ex)
                {
                    throw new InvalidOperationException(
                        $"Trigger pattern '{replace.From}' timed out after {RegexTimeout.TotalMilliseconds:0}ms. " +
                        "Consider simplifying the pattern or increasing RegexTimeout.", ex);
                }
            }
            return text.Replace(replace.From, effectiveTo, StringComparison.Ordinal);
        }

        /// <summary>
        /// Canonicalizes constraints once and rejects statically intersecting candidates of equal rank.
        /// Pairwise construction-time validation is intentionally quadratic for the small rule lists.
        /// </summary>
        private void CompileAndValidateRulePrecedence()
        {
            VariantConstraintSet Normalize(IReadOnlyDictionary<string, string> constraints) =>
                new(constraints.Select(pair => new KeyValuePair<string, string>(
                    _dimensionIndex.TryGetValue(pair.Key, out VariantDimension? dimension) ? dimension.Name : pair.Key,
                    pair.Value)));

            foreach (VariantRule rule in VariantRules) rule.NormalizedConstraints = Normalize(rule.Constraints);
            foreach (OrdinalVariantRule rule in OrdinalVariants) rule.NormalizedConstraints = Normalize(rule.Constraints);
            foreach (TriggerRule trigger in Triggers)
                foreach (TriggerReplace replace in trigger.Replaces)
                    foreach (TriggerReplacementForm form in replace.Forms)
                        form.NormalizedConstraints = Normalize(form.Constraints);

            ValidatePairs(OrdinalVariants, rule => rule.NormalizedConstraints, rule => rule.Priority,
                "UNTS002", "OrdinalVariant", "OrdinalVariants");
            for (int triggerIndex = 0; triggerIndex < Triggers.Count; triggerIndex++)
            {
                TriggerRule trigger = Triggers[triggerIndex];
                for (int replaceIndex = 0; replaceIndex < trigger.Replaces.Count; replaceIndex++)
                {
                    TriggerReplace replace = trigger.Replaces[replaceIndex];
                    string path = $"Triggers[{triggerIndex}].Replaces[{replaceIndex}].Forms";
                    ValidatePairs(replace.Forms, form => form.NormalizedConstraints, form => form.Priority,
                        "UNTS003", $"Trigger form ({trigger.ExecuteAt}, from='{replace.From}', regex={replace.IsRegex})", path);
                }
            }
            ValidateVariantRulePairs();
        }

        /// <summary>Rejects equal-ranked compatible candidates and emits stable indexed diagnostics.</summary>
        private void ValidatePairs<T>(IReadOnlyList<T> candidates, Func<T, VariantConstraintSet> constraints,
            Func<T, int> priority, string errorCode, string family, string path)
        {
            for (int leftIndex = 0; leftIndex < candidates.Count; leftIndex++)
            {
                VariantConstraintSet left = constraints(candidates[leftIndex]);
                for (int rightIndex = leftIndex + 1; rightIndex < candidates.Count; rightIndex++)
                {
                    VariantConstraintSet right = constraints(candidates[rightIndex]);
                    if (left.Specificity != right.Specificity
                        || priority(candidates[leftIndex]) != priority(candidates[rightIndex])
                        || !VariantRulePrecedence.CanMatchTogether(left, right)) continue;
                    int candidatePriority = priority(candidates[leftIndex]);
                    throw new NumberToStringConfigurationException(errorCode, LanguageIdentifier, path,
                        $"Ambiguous {family} rules for culture '{LanguageIdentifier}': {path}[{leftIndex}] {left} and " +
                        $"{path}[{rightIndex}] {right} can both match with specificity {left.Specificity} and priority " +
                        $"{candidatePriority}. Assign distinct priorities or make the constraints mutually exclusive.");
                }
            }
        }

        /// <summary>Validates cumulative rules independently in global and scale evaluation spaces.</summary>
        private void ValidateVariantRulePairs()
        {
            for (int leftIndex = 0; leftIndex < VariantRules.Count; leftIndex++)
            for (int rightIndex = leftIndex + 1; rightIndex < VariantRules.Count; rightIndex++)
            {
                VariantRule left = VariantRules[leftIndex];
                VariantRule right = VariantRules[rightIndex];
                if (left.NormalizedConstraints.Specificity != right.NormalizedConstraints.Specificity
                    || left.Priority != right.Priority
                    || !VariantRulePrecedence.CanMatchTogether(left.NormalizedConstraints, right.NormalizedConstraints)) continue;
                bool globalOverlap = left.Replacements.Any(a => right.Replacements.Any(b => GlobalScopesOverlap(a, b)));
                bool scaleOverlap = left.Replacements.Any(a => right.Replacements.Any(b => ScaleScopesOverlap(a, b)));
                if (!globalOverlap && !scaleOverlap) continue;
                throw new NumberToStringConfigurationException("UNTS001", LanguageIdentifier, "VariantRules",
                    $"Ambiguous VariantRule rules for culture '{LanguageIdentifier}': VariantRules[{leftIndex}] " +
                    $"{left.NormalizedConstraints} and VariantRules[{rightIndex}] {right.NormalizedConstraints} can both match " +
                    $"with specificity {left.NormalizedConstraints.Specificity} and priority {left.Priority}. " +
                    "Assign distinct priorities or make the constraints or evaluation scopes mutually exclusive.");
            }
        }

        /// <summary>Returns whether two global replacements can run for the same numeric value.</summary>
        private static bool GlobalScopesOverlap(ReplacementRule left, ReplacementRule right)
        {
            if (left.OnScale is not null || right.OnScale is not null) return false;
            return left.OnValue is null || right.OnValue is null || left.OnValue.Intersect(right.OnValue).Any();
        }

        /// <summary>Returns whether two scale-filtered replacements can run for the same scale and value.</summary>
        private static bool ScaleScopesOverlap(ReplacementRule left, ReplacementRule right)
        {
            if (left.OnScale is null || right.OnScale is null || !left.OnScale.Intersect(right.OnScale).Any()) return false;
            return left.OnValue is null || right.OnValue is null || left.OnValue.Intersect(right.OnValue).Any();
        }

        /// <summary>
        /// Replaces <paramref name="oldValue"/> at the end of <paramref name="text"/> when it
        /// forms a complete word boundary (preceded by space, hyphen, or start-of-string).
        /// </summary>
        private static string ApplyLastWordReplacement(string text, string oldValue, string newValue)
        {
            if (text.Length < oldValue.Length) return text;
            if (!text.EndsWith(oldValue, StringComparison.Ordinal)) return text;

            int prefixLength = text.Length - oldValue.Length;
            if (prefixLength > 0 && text[prefixLength - 1] is not (' ' or '-'))
                return text;

            return text[..prefixLength] + newValue;
        }

        /// <summary>
        /// Applies configured replacements to a generated textual representation.
        /// When <paramref name="groupNumber"/> is supplied, scale-specific rules for that
        /// level are applied first (before global rules).
        /// </summary>
        /// <remarks>
        /// <para>
        /// The replacement pipeline executes the following stages in order:
        /// </para>
        /// <list type="number">
        ///   <item><description>
        ///     <b>Scale-specific rules</b> (<c>onScale</c> set): applied per-group when
        ///     <paramref name="groupNumber"/> matches. Each matching rule is applied in
        ///     declaration order; multiple rules may fire on the same text (cascading within stage).
        ///   </description></item>
        ///   <item><description>
        ///     <b>Value-filtered global rules</b> (<c>onValue</c> set, no <c>onScale</c>): applied
        ///     only in the final combined pass (<paramref name="groupNumber"/> is <see langword="null"/>)
        ///     using the absolute number value. Applied in declaration order.
        ///   </description></item>
        ///   <item><description>
        ///     <b>Exact global replacement</b>: a single O(1) dictionary lookup on the current text.
        ///     If matched, the method returns immediately — no subsequent stage fires.
        ///   </description></item>
        ///   <item><description>
        ///     <b>Sequential substring replacements</b> (<c>Anywhere</c>, <c>StartsWith</c>,
        ///     <c>EndsWith</c> scopes): applied in declaration order. Each rule sees the output of
        ///     the previous rule, so earlier replacements can create input for later ones (cascading).
        ///   </description></item>
        /// </list>
        /// <para>
        ///   This method is called twice per scale group during <c>ConvertRaw</c>:
        ///   once per-group (stages 1 &amp; 3–4) and once on the fully assembled string (stages 2–4).
        ///   Variant rules and triggers run separately in <see cref="Convert(BigInteger, string[])"/>
        ///   after both <c>ApplyReplacements</c> passes are complete.
        /// </para>
        /// </remarks>
        /// <param name="value">The text to transform.</param>
        /// <param name="groupNumber">
        /// Current scale group index, or <see langword="null"/> for the final combined pass.
        /// 0 = units, 1 = thousands, 2 = millions, etc.
        /// </param>
        /// <param name="numericValue">
        /// For per-group calls: the numeric value of the current group (e.g. 1 for the
        /// thousands group in 1 000). For the final pass: the full absolute number value.
        /// Used to evaluate <see cref="ReplacementRule.OnValue"/> predicates.
        /// <see langword="null"/> suppresses <c>onValue</c> filtering (rule fires regardless).
        /// </param>
        /// <returns>The value after applying any matching replacements.</returns>
        private string ApplyReplacements(string value, int? groupNumber = null, BigInteger? numericValue = null)
        {
            if (string.IsNullOrEmpty(value) || Replacements.Count == 0)
                return value;

            if (groupNumber.HasValue && _scaleReplacements.Length > 0)
            {
                foreach (var rule in _scaleReplacements)
                {
                    if (!rule.OnScale!.Contains(groupNumber.Value)) continue;
                    if (rule.OnValue is not null && (numericValue is null || !rule.OnValue.Contains(numericValue.Value)))
                        continue;
                    value = ApplyVariantReplacement(value, rule);
                }
            }

            // Value-filtered global rules (onValue without onScale): fire only in the final
            // assembled-string pass (groupNumber == null). In the per-group pass numericValue
            // is the group digit value, not the full number — applying here would contradict the
            // documented semantics where the value is the full absolute number.
            if (!groupNumber.HasValue && _valueFilteredGlobalReplacements.Length > 0 && numericValue is not null)
            {
                foreach (var rule in _valueFilteredGlobalReplacements)
                {
                    if (rule.OnValue!.Contains(numericValue.Value))
                        value = ApplyVariantReplacement(value, rule);
                }
            }

            if (_replacementLookup.TryGetValue(value, out var exactMatch))
                return exactMatch;

            foreach (var replacement in _substringReplacements)
            {
                value = replacement.Scope switch
                {
                    ReplacementScope.Anywhere => value.Replace(replacement.OldValue, replacement.NewValue),
                    ReplacementScope.StartsWith when value.StartsWith(replacement.OldValue, StringComparison.Ordinal)
                        => replacement.NewValue + value[replacement.OldValue.Length..],
                    ReplacementScope.EndsWith when value.EndsWith(replacement.OldValue, StringComparison.Ordinal)
                        => value[..^replacement.OldValue.Length] + replacement.NewValue,
                    _ => value,
                };
            }

            return value;
        }

        /// <summary>
        /// Represents a configured replacement rule.
        /// </summary>
        public sealed class ReplacementRule
        {
            /// <summary>
            /// Initializes a new instance of the <see cref="ReplacementRule"/> class.
            /// </summary>
            /// <param name="oldValue">The text that should be replaced.</param>
            /// <param name="newValue">The replacement text.</param>
            /// <param name="scope">The scope that controls how the replacement is applied.</param>
            /// <param name="onScale">
            /// Scale level(s) this rule is restricted to, or <see langword="null"/> for all levels.
            /// 0 = units, 1 = thousands, 2 = millions, etc. Supports range syntax ("1..3", "2,4..").
            /// </param>
            /// <exception cref="ArgumentException">Thrown when <paramref name="oldValue"/> or <paramref name="newValue"/> is null or empty.</exception>
            public ReplacementRule(string oldValue, string newValue, ReplacementScope scope, int? onScale = null)
                : this(oldValue, newValue, scope, onScale.HasValue ? new IntRange<long>(onScale.Value.ToString()) : null, null) { }

            /// <summary>
            /// Initializes a new instance of the <see cref="ReplacementRule"/> class with a
            /// numeric-value filter.
            /// </summary>
            /// <param name="oldValue">The text that should be replaced.</param>
            /// <param name="newValue">The replacement text.</param>
            /// <param name="scope">The scope that controls how the replacement is applied.</param>
            /// <param name="onScale">
            /// Scale level(s) this rule is restricted to, or <see langword="null"/> for all levels.
            /// 0 = units, 1 = thousands, 2 = millions, etc. Supports range syntax ("1..3", "2,4..").
            /// </param>
            /// <param name="onValue">
            /// Optional numeric-value filter. When set with <paramref name="onScale"/>, the rule
            /// only fires when the group's numeric value falls within this range. When set without
            /// <paramref name="onScale"/>, applies to the full number in the final assembled-string pass.
            /// </param>
            /// <exception cref="ArgumentException">Thrown when <paramref name="oldValue"/> or <paramref name="newValue"/> is null or empty.</exception>
            public ReplacementRule(string oldValue, string newValue, ReplacementScope scope, IntRange<long>? onScale, IntRange<long>? onValue)
            {
                if (string.IsNullOrEmpty(oldValue))
                {
                    throw new ArgumentException("Replacement old value must be provided.", nameof(oldValue));
                }

                if (string.IsNullOrEmpty(newValue))
                {
                    throw new ArgumentException("Replacement new value must be provided.", nameof(newValue));
                }

                OldValue = oldValue;
                NewValue = newValue;
                Scope = scope;
                OnScale = onScale;
                OnValue = onValue;
            }

            /// <summary>
            /// Gets the text that should be replaced.
            /// </summary>
            public string OldValue { get; }

            /// <summary>
            /// Gets the replacement text.
            /// </summary>
            public string NewValue { get; }

            /// <summary>
            /// Gets the scope that controls how the replacement is applied.
            /// </summary>
            public ReplacementScope Scope { get; }

            /// <summary>
            /// Gets the scale level(s) this rule is restricted to, or <see langword="null"/> to apply globally.
            /// 0 = units group, 1 = thousands, 2 = millions, etc. Supports ranges ("1..3").
            /// </summary>
            public IntRange<long>? OnScale { get; }

            /// <summary>
            /// Gets the optional numeric-value filter. When non-null and combined with
            /// <see cref="OnScale"/>, the rule only fires when the group's numeric value is
            /// within range. When non-null without <see cref="OnScale"/>, constrains the rule
            /// to matching values in the final assembled-string pass.
            /// </summary>
            public IntRange<long>? OnValue { get; }
        }

        /// <summary>
        /// Parses a comma-separated range expression in the XML attribute syntax and returns
        /// an <see cref="IntRange{T}">IntRange&lt;long&gt;</see> that can be used with
        /// <see cref="IntRange{T}.Contains(T)"/>.
        /// </summary>
        /// <remarks>
        /// Accepted segment syntax (comma-separated list):
        /// <list type="bullet">
        ///   <item><c>5</c> — exact value 5</item>
        ///   <item><c>1..3</c> — inclusive range [1, 3]</item>
        ///   <item><c>..5</c> — all values ≤ 5 (open lower bound)</item>
        ///   <item><c>5..</c> — all values ≥ 5 (open upper bound)</item>
        /// </list>
        /// Example: <c>"1,5..10,20.."</c> matches 1, five through ten, and any value ≥ 20.
        /// </remarks>
        /// <exception cref="ArgumentException">Thrown when <paramref name="s"/> is null or whitespace.</exception>
        /// <exception cref="FormatException">Thrown when a segment cannot be parsed.</exception>
        public static IntRange<long> ParseRangeExpression(string s)
        {
            if (string.IsNullOrWhiteSpace(s))
                throw new ArgumentException("Range expression must not be empty.", nameof(s));

            // IntRange<T> constructor expects "min-max" with "∞" for open bounds.
            // Translate our ".." syntax accordingly.
            var parts = s.Split(',');
            var converted = new string[parts.Length];
            for (int i = 0; i < parts.Length; i++)
            {
                var part = parts[i].Trim();
                int dotIdx = part.IndexOf("..", StringComparison.Ordinal);
                if (dotIdx >= 0)
                {
                    var min = part[..dotIdx].Trim();
                    var max = part[(dotIdx + 2)..].Trim();
                    converted[i] = $"{(min.Length > 0 ? min : "∞")}-{(max.Length > 0 ? max : "∞")}";
                }
                else
                {
                    converted[i] = part;
                }
            }
            return new IntRange<long>(string.Join(",", converted));
        }

        /// <summary>
        /// Declares one dimension of grammatical variation (e.g. "gender") with its ordered
        /// set of values. The first value is the default applied when no explicit variant is requested.
        /// </summary>
        public sealed class VariantDimension
        {
            /// <summary>
            /// Initializes a new instance of the <see cref="VariantDimension"/> class.
            /// </summary>
            /// <param name="name">The canonical English dimension name (e.g. "gender", "case").</param>
            /// <param name="values">The ordered list of valid values; the first is the default.</param>
            /// <param name="localName">Optional language-specific alias (e.g. "genus" for German, "sijamuoto" for Finnish).</param>
            public VariantDimension(string name, IReadOnlyList<string> values, string? localName = null)
            {
                ArgumentException.ThrowIfNullOrEmpty(name);
                ArgumentNullException.ThrowIfNull(values);
                Name = name;
                Values = values.ToImmutableArray();
                LocalName = localName;
            }

            /// <summary>Gets the canonical English dimension name (e.g. "gender", "case").</summary>
            public string Name { get; }

            /// <summary>Gets the optional language-specific alias for this dimension (e.g. "genus", "sijamuoto").</summary>
            public string? LocalName { get; }

            /// <summary>Gets the ordered list of valid values. The first value is the default.</summary>
            public IReadOnlyList<string> Values { get; }

            /// <summary>Gets the default value (first declared), or <see langword="null"/> when the list is empty.</summary>
            public string? DefaultValue => Values.Count > 0 ? Values[0] : null;
        }

        /// <summary>
        /// Associates a set of dimension constraints with replacement rules to apply
        /// when all constraints are satisfied.
        /// </summary>
        public sealed class VariantRule
        {
            /// <summary>
            /// Initializes a new instance of the <see cref="VariantRule"/> class.
            /// </summary>
            /// <param name="constraints">Dimension name → required value pairs.</param>
            /// <param name="replacements">Replacement rules applied when this variant is active.</param>
            /// <param name="priority">Priority of the rule.</param>
            public VariantRule(IReadOnlyDictionary<string, string> constraints, IReadOnlyList<ReplacementRule> replacements, int priority = 0)
            {
                ArgumentNullException.ThrowIfNull(constraints);
                ArgumentNullException.ThrowIfNull(replacements);
                Constraints = constraints.ToImmutableDictionary(StringComparer.OrdinalIgnoreCase);
                Replacements = replacements.ToImmutableArray();
                Priority = priority;
                NormalizedConstraints = new VariantConstraintSet(Constraints);
            }

            /// <summary>Gets the dimension constraints (name → required value).</summary>
            public IReadOnlyDictionary<string, string> Constraints { get; }

            /// <summary>Gets the replacement rules applied when all constraints are satisfied.</summary>
            public IReadOnlyList<ReplacementRule> Replacements { get; }

            /// <summary>
            /// Gets the number of dimension constraints. Used to order rules from least to most specific.
            /// </summary>
            public int Specificity => NormalizedConstraints.Specificity;
            /// <summary>Gets composition precedence; higher values are applied later after specificity.</summary>
            public int Priority { get; }
            /// <summary>Gets constraints normalized by the owning converter.</summary>
            internal VariantConstraintSet NormalizedConstraints { get; set; }
        }

        /// <summary>
        /// Associates dimension constraints with variant-specific ordinal configuration
        /// (exceptions, word rules, ordinal-only replacements, suffix, and removeTrailing override).
        /// All fields fall through to the base ordinal config when absent.
        /// </summary>
        public sealed class OrdinalVariantRule
        {
            /// <summary>
            /// Initializes a new instance of <see cref="OrdinalVariantRule"/> without ordinal replacements.
            /// </summary>
            public OrdinalVariantRule(
                IReadOnlyDictionary<string, string> constraints,
                IReadOnlyDictionary<long, string> exceptions,
                IReadOnlyDictionary<string, string> wordRules,
                string? suffix,
                string? removeTrailing,
                int priority = 0)
                : this(constraints, exceptions, wordRules, suffix, removeTrailing, [], priority)
            {
            }

            /// <summary>
            /// Initializes a new instance of <see cref="OrdinalVariantRule"/> with ordinal-only replacements.
            /// </summary>
            /// <param name="constraints">The dimension constraints.</param>
            /// <param name="exceptions">The variant whole-number exceptions.</param>
            /// <param name="wordRules">The variant last-word rules.</param>
            /// <param name="suffix">The variant suffix override, or <see langword="null"/>.</param>
            /// <param name="removeTrailing">The variant removeTrailing override, or <see langword="null"/>.</param>
            /// <param name="replacements">
            /// Replacements applied, for this variant only, to the assembled cardinal before the ordinal
            /// transformation (after the base ordinal replacements); copied into an immutable snapshot.
            /// </param>
            /// <param name="priority">Explicit precedence after specificity.</param>
            public OrdinalVariantRule(
                IReadOnlyDictionary<string, string> constraints,
                IReadOnlyDictionary<long, string> exceptions,
                IReadOnlyDictionary<string, string> wordRules,
                string? suffix,
                string? removeTrailing,
                IReadOnlyList<ReplacementRule> replacements,
                int priority = 0)
            {
                ArgumentNullException.ThrowIfNull(constraints);
                ArgumentNullException.ThrowIfNull(exceptions);
                ArgumentNullException.ThrowIfNull(wordRules);
                ArgumentNullException.ThrowIfNull(replacements);
                Constraints = constraints.ToImmutableDictionary(StringComparer.OrdinalIgnoreCase);
                Exceptions = exceptions.ToImmutableDictionary();
                WordRules = wordRules.ToImmutableDictionary();
                Replacements = replacements.ToImmutableArray();
                Suffix = suffix;
                RemoveTrailing = removeTrailing;
                Priority = priority;
                NormalizedConstraints = new VariantConstraintSet(Constraints);
            }

            /// <summary>Gets the variant ordinal-only replacements (see <see cref="NumberToStringConverterOptions.OrdinalReplacements"/>).</summary>
            public IReadOnlyList<ReplacementRule> Replacements { get; }

            /// <summary>Gets the dimension constraints that must all be satisfied for this variant to apply.</summary>
            public IReadOnlyDictionary<string, string> Constraints { get; }
            /// <summary>Gets variant-specific whole-number ordinal exceptions.</summary>
            public IReadOnlyDictionary<long, string> Exceptions { get; }
            /// <summary>Gets variant-specific last-word ordinal rules.</summary>
            public IReadOnlyDictionary<string, string> WordRules { get; }
            /// <summary>Gets the variant suffix override, or <see langword="null"/> to inherit the base suffix.</summary>
            public string? Suffix { get; }
            /// <summary>Gets the variant removeTrailing override, or <see langword="null"/> to inherit the base value.</summary>
            public string? RemoveTrailing { get; }
            /// <summary>Gets the number of dimension constraints (used for specificity ordering).</summary>
            public int Specificity => NormalizedConstraints.Specificity;
            /// <summary>Gets explicit precedence; higher values win after specificity.</summary>
            public int Priority { get; }
            /// <summary>Gets constraints normalized by the owning converter.</summary>
            internal VariantConstraintSet NormalizedConstraints { get; set; }
        }

        /// <summary>
        /// Converts a group of digits to its string representation based on its group number, with the
        /// default <see cref="Groups"/> tables.
        /// </summary>
        public string ConvertGroup(int groupNumber, long number) => ConvertGroup(_defaultGroupTable, groupNumber, number);

        /// <summary>
        /// Converts a group of digits to its string representation with the digit tables and fusion
        /// plans of <paramref name="table"/>.
        /// </summary>
        /// <param name="table">The default or scale-scoped table.</param>
        /// <param name="groupNumber">The group level (1 = units, 2 = tens …).</param>
        /// <param name="number">The value of the group, below 10^<paramref name="groupNumber"/>.</param>
        /// <param name="afterNonZero">
        /// Whether a higher digit of the whole number (of this group or of a higher group) is non-zero. The
        /// digit of this position then uses its <see cref="DigitType.InnerString"/> and
        /// <see cref="DigitType.InnerBuildString"/> when they are configured (e.g. Vietnamese "không trăm" for
        /// the zero hundreds of a group after the thousands, Chinese 零 for a skipped position).
        /// </param>
        /// <returns>The group text (empty for level 0).</returns>
        private string ConvertGroup(GroupTable table, int groupNumber, long number, bool afterNonZero = false)
            => ConvertGroup(table, groupNumber, number, afterNonZero, out _);

        /// <summary>
        /// Converts a group of digits and reports whether its text already contains the
        /// <see cref="FinalComponentConnector"/>.
        /// </summary>
        /// <param name="table">The default or scale-scoped table.</param>
        /// <param name="groupNumber">The group level (1 = units, 2 = tens …).</param>
        /// <param name="number">The value of the group, below 10^<paramref name="groupNumber"/>.</param>
        /// <param name="afterNonZero">Whether a higher digit of the whole number is non-zero (see the overload above).</param>
        /// <param name="hasFinalConnector">
        /// <see langword="true"/> when the connector was placed inside this group: a group of two components or more.
        /// Walking outward from the last component, the first junction joining a non-zero digit to a non-empty lower
        /// part receives it; every outer junction then sees the flag and composes normally. An exception (e.g. 15)
        /// or a single digit is one component and reports <see langword="false"/>.
        /// </param>
        /// <param name="ordinalBase">
        /// Whether the group holds the last constituent of an ordinal base: a digit standing alone (no lower text)
        /// then uses its <see cref="DigitType.OrdinalBaseString"/>, when configured, instead of its standalone form.
        /// </param>
        /// <returns>The group text (empty for level 0).</returns>
        private string ConvertGroup(GroupTable table, int groupNumber, long number, bool afterNonZero, out bool hasFinalConnector,
            bool ordinalBase = false)
        {
            hasFinalConnector = false;
            var groups = table.Digits;
            if (groupNumber < 0)
                throw new ArgumentOutOfRangeException(nameof(groupNumber),
                    $"groupNumber must be non-negative; got {groupNumber}.");
            if (number < 0)
                throw new ArgumentOutOfRangeException(nameof(number),
                    $"number must be non-negative; got {number}.");
            if (groupNumber == 0) return string.Empty;
            if (!groups.ContainsKey(groupNumber))
                throw new ArgumentOutOfRangeException(nameof(groupNumber),
                    $"groupNumber {groupNumber} is not a configured group index. " +
                    $"Valid indices: {string.Join(", ", groups.Keys.OrderBy(k => k))}.");

            if (groupNumber > 1 && Exceptions.TryGetValue(number, out var value)) return value;

            // Use exact integer power from the pre-computed table to avoid floating-point imprecision.
            int powerIndex = groupNumber - 1;
            if (powerIndex >= _decimalPowersOfTen.Length)
                throw new ArgumentOutOfRangeException(nameof(groupNumber),
                    $"groupNumber {groupNumber} exceeds the supported maximum of {_decimalPowersOfTen.Length}.");
            long group = _decimalPowersOfTen[powerIndex];

            // Reject values that exceed the range representable by this group.
            // _decimalPowersOfTen[groupNumber] is the exclusive upper bound (e.g., 10 for group 1, 100 for group 2).
            // For the last supported group (groupNumber == _decimalPowersOfTen.Length) the bound would be 10^19,
            // which exceeds long, so only the non-negative check above applies.
            if (groupNumber < _decimalPowersOfTen.Length)
            {
                long upperExclusive = _decimalPowersOfTen[groupNumber];
                if (number >= upperExclusive)
                    throw new ArgumentOutOfRangeException(nameof(number),
                        $"number must be in the range [0, {upperExclusive - 1}] for groupNumber {groupNumber}; got {number}.");
            }
            var (groupValue, remainder) = long.DivRem(number, group);

            // The lower positions follow a non-zero digit as soon as this one or a higher one is non-zero.
            var leftText = ConvertGroup(table, groupNumber - 1, remainder, afterNonZero || groupValue != 0, out bool lowerHasFinalConnector, ordinalBase);
            var valueText = groups[groupNumber][groupValue];
            string stringValue = afterNonZero && valueText.InnerString != null ? valueText.InnerString : valueText.StringValue;
            string buildString = afterNonZero && valueText.InnerBuildString != null ? valueText.InnerBuildString : valueText.BuildString!;

            // A digit standing alone ends its group; in an ordinal base it is the constituent the ordinal is derived
            // from, whose derivational base replaces the agreed standalone form (deux cents → deux cent → deux centième).
            if (string.IsNullOrEmpty(leftText))
                return ordinalBase && valueText.OrdinalBaseString != null ? valueText.OrdinalBaseString : stringValue;

            // A configured <Fusion> replaces buildString for this junction (validated at load to
            // never overlap the intra-group connector below). "leftText" is the lower sub-group,
            // i.e. the fusion's right constituent.
            if (table.FusionPlans != null && TryGetFusionPlan(table, groupNumber, groupValue, remainder, out var fusion))
                return ComposeFusion(fusion, stringValue, leftText);

            // Inject intra-group connector at the hundreds level when there are hundreds AND remainder < threshold
            if (groupNumber == 3 && _intraGroupConnector != null && groupValue > 0 && remainder > 0 && remainder < _intraGroupConnectorThreshold)
                return buildString.Replace("*", _intraGroupConnector + Separator + leftText);

            // The final-component connector (never combined with a fusion or the intra-group connector, rejected at
            // load) joins a non-zero digit to a lower part that is still a single component; a zero digit only passes
            // the lower part through.
            if (_finalComponentConnector != null)
            {
                hasFinalConnector = lowerHasFinalConnector || groupValue != 0;
                if (groupValue != 0 && !lowerHasFinalConnector)
                    return buildString.Replace("*", _finalComponentConnector + Separator + leftText);
            }

            return buildString.Replace("*", leftText);
        }

        /// <summary>
        /// Rejects a <see cref="FinalComponentConnector"/> combined with a primitive that rewrites the same junctions:
        /// the group connector (between groups), the final-group connector (before the last group), the intra-group
        /// connector (after the hundreds) and a <c>Fusion</c> (inside a group, of the default or of a scale-scoped
        /// table). Their joint semantics are undefined. The <see cref="FinalGroupConnector"/> alone combines with every
        /// other primitive: it only claims the junction before the last group.
        /// </summary>
        /// <exception cref="ArgumentException">The connector is combined with one of these primitives.</exception>
        private void ValidateFinalComponentConnector()
        {
            if (_finalComponentConnector == null) return;
            string? conflict = _groupConnector != null ? nameof(NumberToStringConverterOptions.GroupConnector)
                : _finalGroupConnector != null ? nameof(NumberToStringConverterOptions.FinalGroupConnector)
                : _intraGroupConnector != null ? nameof(NumberToStringConverterOptions.IntraGroupConnector)
                : HasFusions(_defaultGroupTable) || _scopedGroupTables.Any(scoped => HasFusions(scoped.Table)) ? "Fusion"
                : null;
            if (conflict != null)
                throw new ArgumentException(
                    $"Language '{LanguageIdentifier}': FinalComponentConnector '{_finalComponentConnector}' cannot be combined with {conflict}, which rewrites the same junctions.",
                    nameof(NumberToStringConverterOptions.FinalComponentConnector));

            static bool HasFusions(GroupTable table) => table.Digits.Values.Any(g => g.Values.Any(d => d.Fusions is { Count: > 0 }));
        }

        /// <summary>The configured group pattern (snapshot); empty for uniform groups.</summary>
        private ImmutableArray<int> _groupPattern = [];

        /// <summary>
        /// Width of each group up to the last explicit width of <see cref="_groupPattern"/> (the uniform width
        /// alone when no pattern is configured); groups beyond the array repeat its last entry.
        /// </summary>
        private int[] _groupWidths = [];

        /// <summary>10^width of each entry of <see cref="_groupWidths"/>, precomputed for <see cref="ConvertRaw"/>.</summary>
        private BigInteger[] _groupDivisors = [];

        /// <summary>
        /// Validates and snapshots the group pattern against the default digit tables: every width must be
        /// renderable by those tables (between 1 and their highest level). Without a pattern, every group has
        /// the width of the highest level, which is the historical decomposition.
        /// </summary>
        /// <param name="pattern">The configured pattern, or <see langword="null"/>/empty for uniform groups.</param>
        /// <exception cref="ArgumentException">A width is not between 1 and the highest digit level.</exception>
        private void CompileGroupPattern(IReadOnlyList<int>? pattern)
        {
            int maxLevel = _defaultGroupTable.Digits.Keys.Max();
            int[] snapshot = pattern is null ? [] : [.. pattern];
            for (int i = 0; i < snapshot.Length; i++)
            {
                if (snapshot[i] < 1 || snapshot[i] > maxLevel)
                    throw new ArgumentException(
                        $"GroupPattern[{i}] = {snapshot[i]}: every group width must be between 1 and the highest digit level ({maxLevel}).",
                        nameof(NumberToStringConverterOptions.GroupPattern));
            }
            _groupPattern = [.. snapshot];
            _groupWidths = snapshot.Length == 0 ? [maxLevel] : snapshot;
            _groupDivisors = [.. _groupWidths.Select(width => BigInteger.Pow(10, width))];
        }

        /// <summary>
        /// Largest number of digits a paired multiplier may span: the multiplier of a scale is a <see cref="long"/>
        /// throughout the scale pipeline (lexical form selectors, <c>onValue</c> predicates), and 10^18 − 1 is the
        /// largest power-of-ten bound below <see cref="long.MaxValue"/>.
        /// </summary>
        private const int MaxPairedMultiplierDigits = 18;

        /// <summary>
        /// Rejects a <see cref="NumberScale.PairedScalesFrom"/> whose paired multipliers could exceed a
        /// <see cref="long"/>: the two groups of every pair must hold at most <see cref="MaxPairedMultiplierDigits"/>
        /// digits together (a uniform group size of 9 at most). Checked once, at construction, so that such a
        /// configuration fails explicitly instead of overflowing during a conversion.
        /// </summary>
        /// <exception cref="ArgumentException">A pair of groups is wider than <see cref="MaxPairedMultiplierDigits"/> digits.</exception>
        private void ValidatePairedScaleWidths()
        {
            if (Scale?.PairedScalesFrom is not int from) return;
            // Beyond the explicit widths every group repeats the last one, so these pairs cover every combination.
            int last = Math.Max(from, _groupWidths.Length) + 2;
            for (int group = from; group < last; group += 2)
            {
                int digits = GetGroupWidth(group) + GetGroupWidth(group + 1);
                if (digits > MaxPairedMultiplierDigits)
                    throw new ArgumentException(
                        $"NumberScale.PairedScalesFrom = {from}: the multiplier of scale {group} spans groups {group} and {group + 1}, " +
                        $"{digits} digits, more than the {MaxPairedMultiplierDigits} a paired multiplier supports (group size 9 at most).",
                        nameof(NumberToStringConverterOptions.Scale));
            }
        }

        /// <summary>Returns the digit width of the group at <paramref name="groupNumber"/> (0 = units).</summary>
        /// <param name="groupNumber">The group index.</param>
        /// <returns>The number of digits of that group.</returns>
        private int GetGroupWidth(int groupNumber) => _groupWidths[Math.Min(groupNumber, _groupWidths.Length - 1)];

        /// <summary>Whether the groups do not all have the same width (a pattern such as 3,2).</summary>
        private bool HasMixedGroupWidths => _groupWidths.Distinct().Count() > 1;

        /// <summary>
        /// Builds the textual representation of a fraction using existing conversion helpers.
        /// </summary>
        /// <param name="numerator">The numerator of the fraction.</param>
        /// <param name="denominator">The denominator of the fraction.</param>
        /// <param name="allowFractionNames">When <see langword="true"/>, uses named fraction suffixes when available.</param>
        /// <param name="variants">Optional variant dimension values (e.g. gender) forwarded to the numerator/denominator conversions.</param>
        /// <returns>The textual representation of the fraction.</returns>
        /// <exception cref="NotSupportedException">
        /// The language implements <see cref="IFractionLanguageSpecifics"/> and has no reading for this fraction.
        /// </exception>
        private string BuildFractionText(BigInteger numerator, BigInteger denominator, bool allowFractionNames = true, string[]? variants = null)
        {
            string[] v = variants ?? [];
            if (allowFractionNames &&
                TryGetBase10FractionDigits(denominator, out int digits) &&
                Fractions.TryGetValue(digits, out var suffix) &&
                BigInteger.Abs(numerator) <= long.MaxValue)
            {
                var forced = _fractionForcedVariants.TryGetValue(digits, out var fv) ? fv : ForcedVariantSet.Empty;
                var query = forced.Overlay(BuildVariantQuery(v));
                // Numerator is a sub-expression; do not apply MaxNumber guard.
                string valueText = BuildCardinalFragment(numerator, query);
                return string.Concat(valueText, Separator, suffix.ToPlural((long)BigInteger.Abs(numerator))).Trim();
            }

            // A language whose fraction is not "numerator, connector, denominator cardinal" spells the denominator in
            // the form its numerator governs and names the variants it forces on the numerator; the numerator still
            // goes through the cardinal pipeline. Without a sourced reading the language fails closed.
            if (LanguageSpecifics is IFractionLanguageSpecifics fractionSpecifics)
            {
                var query = BuildVariantQuery(v);
                // A built-in plugin that declines scale nouns reads them from this converter (NTS-42 F).
                bool found = fractionSpecifics is IScaleNounFractionLanguageSpecifics scaleNounSpecifics
                    ? scaleNounSpecifics.TryGetFractionDenominator(numerator, denominator, query, ScaleNouns, out var reading)
                    : fractionSpecifics.TryGetFractionDenominator(numerator, denominator, query, out reading);
                if (!found || reading is null)
                    throw new NotSupportedException(
                        $"Language '{LanguageIdentifier}' has no sourced reading for the fraction {numerator}/{denominator}.");
                // A built-in language may spell the numerator itself (an oblique case the cardinal pipeline cannot form).
                // The text is already declined, so only the user's raw adjustment applies to it, as it does to every
                // cardinal fragment; the morphology rules and end triggers of the pipeline are not re-run on it.
                if (reading.NumeratorText is string spelledNumerator)
                    return string.Concat(ApplyRawAdjustment(spelledNumerator), Separator, reading.Text).Trim();
                var numeratorForced = CanonicalizeForcedVariants(reading.NumeratorForcedVariants, "IFractionLanguageSpecifics.NumeratorForcedVariants");
                // The numerator is a sub-expression; do not apply MaxNumber guard.
                string fractionNumerator = BuildCardinalFragment(numerator, numeratorForced.Overlay(query));
                return string.Concat(fractionNumerator, Separator, reading.Text).Trim();
            }

            // Numerator and denominator are sub-expressions; do not apply MaxNumber guard.
            string numeratorText = BuildCardinalFragment(numerator, v);
            string denominatorText = BuildCardinalFragment(denominator, v);

            string connector = FractionSeparator;
            return string.Concat(numeratorText, Separator, connector, Separator, denominatorText).Trim();
        }

        /// <inheritdoc cref="INumberToStringConverter.ConvertOrdinal(int)"/>
        public string ConvertOrdinal(int number) => ConvertOrdinal((long)number, []);

        /// <inheritdoc cref="INumberToStringConverter.ConvertOrdinal(int, string[])"/>
        public string ConvertOrdinal(int number, params string[] variants) => ConvertOrdinal((long)number, variants);

        /// <inheritdoc cref="INumberToStringConverter.ConvertOrdinal(long)"/>
        public string ConvertOrdinal(long number) => ConvertOrdinal(number, []);

        /// <inheritdoc cref="INumberToStringConverter.ConvertOrdinal(long, string[])"/>
        public string ConvertOrdinal(long number, params string[] variants)
        {
            EnsureOrdinalSupported();
            if (number == long.MinValue)
                throw new ArgumentOutOfRangeException(nameof(number),
                    "long.MinValue cannot be converted to ordinal because its absolute value exceeds long.MaxValue.");
            bool isNegative = number < 0;
            long absNumber = Math.Abs(number);
            var activeVariants = BuildVariantQuery(variants);
            string ordinal = BuildOrdinalFragment(absNumber, variants, activeVariants);
            string final = LanguageSpecifics.FinalizeWriting(LanguageIdentifier, ordinal);
            if (!string.IsNullOrEmpty(OrdinalPrefix))
                final = OrdinalPrefix + final;
            return isNegative ? Minus.Replace("*", final) : final;
        }

        /// <summary>Builds an unsigned ordinal fragment through adjustment and end triggers, without language finalization.</summary>
        /// <param name="number">The non-negative ordinal value.</param>
        /// <param name="variants">The caller-supplied variants.</param>
        /// <param name="activeVariants">The resolved variant query.</param>
        /// <param name="hasExplicitVariantIntent">Whether caller or constituent constraints intentionally select a variant.</param>
        /// <returns>The unfinalized ordinal fragment.</returns>
        private string BuildOrdinalFragment(
            long number,
            string[] variants,
            IReadOnlyDictionary<string, string>? activeVariants = null,
            bool? hasExplicitVariantIntent = null)
        {
            activeVariants ??= BuildVariantQuery(variants);
            bool explicitVariantIntent = hasExplicitVariantIntent ?? variants.Length > 0;
            // The forced groups of the cardinal text survive the ordinal transformation unless it rewrote them: the
            // end triggers, run with the caller's query, leave the ones still found untouched.
            var shielded = NewShieldedGroups();
            string ordinal = BuildOrdinalCore(number, activeVariants, explicitVariantIntent, shielded);
            ordinal = ApplyRawAdjustment(ordinal);
            return ApplyShielded(ordinal, shielded, text => ApplyTriggers(text, TriggerAt.End, null, activeVariants));
        }

        /// <summary>
        /// Builds an unsigned ordinal through the ordinal plugin, then the declarative pipeline, without
        /// raw adjustment, end triggers, prefix or finalization. Used for the whole value and, by
        /// <see cref="OrdinalCompositionRules"/>, for each composed part.
        /// </summary>
        /// <param name="number">The non-negative ordinal value.</param>
        /// <param name="activeVariants">The resolved variant query.</param>
        /// <param name="explicitVariantIntent">Whether a caller or constituent explicitly selected a variant.</param>
        /// <param name="shieldedGroups">
        /// When not <see langword="null"/>, receives in text order the forced groups of the cardinal texts the ordinal
        /// is built from (see <see cref="ConvertRaw"/>), for the caller's later passes.
        /// </param>
        /// <returns>The unadjusted ordinal.</returns>
        private string BuildOrdinalCore(long number, IReadOnlyDictionary<string, string> activeVariants, bool explicitVariantIntent,
            List<string>? shieldedGroups = null)
        {
            if (LanguageSpecifics is IOrdinalLanguageSpecifics ordinalPlugin)
            {
                if (ordinalPlugin.TryConvertOrdinal(number, activeVariants, out var pluginResult))
                    return pluginResult!;
                if (!HasDeclarativeOrdinalSupport)
                    throw new NotSupportedException(
                        $"Language '{LanguageIdentifier}' has no ordinal fallback for value {number}.");
            }
            return BuildDeclarativeOrdinalFragment(number, activeVariants, explicitVariantIntent, shieldedGroups);
        }

        /// <summary>
        /// Builds an ordinal fragment using configured exceptions, variants, word rules, and affixes.
        /// Order: whole-number exceptions (variant, then base), then an applicable
        /// <see cref="OrdinalCompositionRules"/> entry (head and tail built recursively), then — for a
        /// round value covered by <see cref="OrdinalScaleRules"/> — the scale-noun text, otherwise the
        /// variant-transformed cardinal; the text then goes through the ordinal replacements and the
        /// ordinal transformation.
        /// </summary>
        /// <param name="number">The non-negative ordinal value.</param>
        /// <param name="activeVariants">The resolved variant query.</param>
        /// <param name="explicitVariantIntent">Whether a caller or constituent explicitly selected a variant.</param>
        /// <param name="shieldedGroups">Receives the forced groups of the cardinal text, or <see langword="null"/>.</param>
        /// <returns>The unadjusted declarative ordinal fragment.</returns>
        private string BuildDeclarativeOrdinalFragment(
            long number,
            IReadOnlyDictionary<string, string> activeVariants,
            bool explicitVariantIntent,
            List<string>? shieldedGroups = null)
        {
            // Find the most specific matching ordinal variant
            OrdinalVariantRule? activeVariant = FindBestOrdinalVariant(activeVariants);

            // When the caller specifies no variants, BuildVariantQuery injects dimension
            // defaults (e.g. {gender=masculine}), which would incorrectly select a variant
            // exception over the explicit string= base form. Check OrdinalExceptions first
            // so that string="form" is treated as the true no-variant fallback.
            if (!explicitVariantIntent && OrdinalExceptions.TryGetValue(number, out var baseException))
                return baseException;

            // Exceptions: variant first, then base
            else if (activeVariant?.Exceptions.TryGetValue(number, out var varException) == true)
                return varException;
            else if (OrdinalExceptions.TryGetValue(number, out var exception))
                return exception;
            // An analytic composition (numeric head + tail, each through the whole pipeline) comes next.
            else if (TryComposeOrdinal(number, activeVariants, explicitVariantIntent, shieldedGroups, out string composed))
                return composed;
            else
            {
                string raw;
                // A round value covered by an OrdinalScale rule is formed on its scale noun, never on
                // the assembled cardinal; the cardinal variant rules were applied to its multiplier only,
                // since they agree a cardinal, not the joined multiplier + noun text.
                if (!TryBuildRoundScaleText(number, activeVariants, shieldedGroups, out raw))
                {
                    var shielded = NewShieldedGroups();
                    raw = number == 0 ? Zero : ConvertRaw((BigInteger)number, activeVariants, shielded, ordinalBase: true);
                    raw = ApplyShielded(raw, shielded, text => ApplyVariantRules(text, activeVariants, number));
                    if (shielded is { Count: > 0 }) shieldedGroups?.AddRange(shielded);
                }
                // Ordinal-only replacements see the assembled, variant-transformed cardinal and run
                // before the ordinal transformation (word rules, stems, removeTrailing, suffix).
                raw = ApplyOrdinalReplacements(raw, activeVariant);
                string ordinal = ApplyOrdinalTransform(raw, activeVariant, out bool formed, noExplicitVariants: !explicitVariantIntent);
                // NTS-12: an unchanged cardinal is a legitimate ordinal for some non-zero values
                // (e.g. Hebrew above ten), but never for zero. Zero needs an explicit formation:
                // a zero exception (handled above), a word rule, a suffix or a prefix.
                if (number == 0 && !formed && string.IsNullOrEmpty(OrdinalPrefix))
                    throw new NotSupportedException(
                        $"Language '{LanguageIdentifier}' has no ordinal form for zero.");
                return ordinal;
            }
        }

        private OrdinalVariantRule? FindBestOrdinalVariant(IReadOnlyDictionary<string, string> query)
        {
            if (OrdinalVariants.Count == 0) return null;
            return VariantRulePrecedence.SelectBestUnique(
                OrdinalVariants, rule => rule.NormalizedConstraints, rule => rule.Priority,
                query, "OrdinalVariants");
        }

        /// <inheritdoc cref="INumberToStringConverter.ConvertOrdinal(BigInteger)"/>
        public string ConvertOrdinal(BigInteger number)
        {
            EnsureOrdinalSupported();
            if (number < long.MinValue || number > long.MaxValue)
                throw new ArgumentOutOfRangeException(nameof(number),
                    $"Ordinal conversion is limited to the range [{long.MinValue}, {long.MaxValue}]. " +
                    $"The supplied value {number} is outside that range.");
            return ConvertOrdinal((long)number, []);
        }

        /// <inheritdoc cref="INumberToStringConverter.ConvertOrdinal(BigInteger, string[])"/>
        public string ConvertOrdinal(BigInteger number, params string[] variants)
        {
            EnsureOrdinalSupported();
            if (number < long.MinValue || number > long.MaxValue)
                throw new ArgumentOutOfRangeException(nameof(number),
                    $"Ordinal conversion is limited to the range [{long.MinValue}, {long.MaxValue}]. " +
                    $"The supplied value {number} is outside that range.");
            return ConvertOrdinal((long)number, variants);
        }

        /// <inheritdoc cref="INumberToStringConverter.ConvertCurrency(decimal, CurrencyDefinition)"/>
        public string ConvertCurrency(decimal amount, CurrencyDefinition currency)
            => ConvertCurrency(amount, currency, []);

        /// <inheritdoc cref="INumberToStringConverter.ConvertCurrency(decimal, CurrencyDefinition, string[])"/>
        public string ConvertCurrency(decimal amount, CurrencyDefinition currency, params string[] variants)
        {
            ArgumentNullException.ThrowIfNull(currency);
            if (currency.SubunitDigits < 0 || currency.SubunitDigits > 18)
                throw new ArgumentOutOfRangeException(nameof(currency),
                    $"SubunitDigits must be between 0 and 18 (inclusive); got {currency.SubunitDigits}.");

            // CurrencyDefinition is supplied per call, not owned by the converter at construction,
            // so its ForcedVariants are validated and canonicalized here — before any fragment is
            // rendered — rather than once at converter construction time (as time units and
            // fractions are). Only the canonicalized sets (aliases resolved) are used below.
            var canonicalUnitForced = CanonicalizeForcedVariants(currency.UnitForcedVariants, "CurrencyDefinition.UnitForcedVariants");
            var canonicalSubunitForced = CanonicalizeForcedVariants(currency.SubunitForcedVariants, "CurrencyDefinition.SubunitForcedVariants");

            bool isNegative = amount < 0;
            // Avoid unary negation of extreme values: extract sign and magnitude separately.
            decimal absAmount = isNegative ? decimal.Negate(amount) : amount;

            // Use BigInteger for the unit part so amounts above long.MaxValue are supported.
            BigInteger units = (BigInteger)decimal.Truncate(absAmount);
            decimal fractional = absAmount - (decimal)units;

            // Compute subunit factor with exact decimal arithmetic instead of Math.Pow (double).
            long subunitFactor = _decimalPowersOfTen[currency.SubunitDigits];
            long subunits = (long)decimal.Round(fractional * subunitFactor, MidpointRounding.AwayFromZero);

            // Carry: rounding may push subunits to subunitFactor (e.g. 1.999m → subunits=100).
            units += subunits / subunitFactor;
            subunits %= subunitFactor;

            // The whole-currency component retains the public cardinal limit after rounding carry;
            // subunits remain exempt because they are an internal sub-expression.
            if (MaxNumber.HasValue && units > MaxNumber.Value)
                throw new ArgumentOutOfRangeException(nameof(amount),
                    $"The units component exceeds the maximum supported number ({MaxNumber.Value}).");

            var baseQuery = BuildVariantQuery(variants);

            string unitName = units == BigInteger.One ? currency.UnitSingular : currency.UnitPlural;
            // The numeral governs the currency noun: the language's currency context overlays the caller's variants,
            // and the currency's own constraints (its gender, for instance) overlay both.
            var currencyQuery = _currencyForcedVariants.Overlay(baseQuery);
            string result = BuildCurrencyAmount(units, canonicalUnitForced.Overlay(currencyQuery), unitName);

            if (subunits > 0)
            {
                string subunitName = subunits == 1 ? currency.SubunitSingular : currency.SubunitPlural;
                // Subunits are a sub-expression; do not check MaxNumber for them.
                string subunitsText = BuildCurrencyAmount(subunits, canonicalSubunitForced.Overlay(currencyQuery), subunitName);
                result = result + Separator + currency.Connector + Separator + subunitsText;
            }

            return FinalizePhrase(result, isNegative);
        }

        /// <summary>
        /// Builds one currency amount, unit or subunit: the numeral governing the noun, then the noun (NTS-30, NTS-51,
        /// NTS-52). In order: the cardinal fragment rendered with <paramref name="query"/> (caller, language currency
        /// context and currency variants already overlaid), the <see cref="CurrencyReplacements"/> that apply before
        /// <paramref name="noun"/>, then <see cref="Separator"/> and the noun junction
        /// (<see cref="BuildCurrencyNounJunction"/>).
        /// </summary>
        /// <param name="count">The non-negative count.</param>
        /// <param name="query">The effective variant query of the numeral.</param>
        /// <param name="noun">The currency noun, already in the number the count selects.</param>
        /// <returns>The unfinalized amount.</returns>
        private string BuildCurrencyAmount(BigInteger count, IReadOnlyDictionary<string, string> query, string noun)
        {
            string numeral = BuildCardinalFragment(count, query);
            foreach (var rule in _currencyReplacements)
                if (rule.AppliesBefore(noun))
                    numeral = ApplyVariantReplacement(numeral, rule.Replacement);
            return numeral + Separator + BuildCurrencyNounJunction(count, noun);
        }

        /// <summary>
        /// Builds what follows the numeral of a currency amount and its <see cref="Separator"/> (NTS-52): the noun alone
        /// when the selected connector is empty, otherwise the connector, its noun separator (the
        /// <see cref="Separator"/> by default) and the noun. The connector is the effective
        /// <see cref="CurrencyNounConnector"/> resolved for this amount: among its substitutions whose constraints all
        /// hold, the most specific wins, the first declared at equal specificity; the default otherwise. The decision
        /// reads the count and its group structure (<see cref="GetTerminalScaleIndex"/>), and the noun only through the
        /// declared <see cref="CurrencyNounConnectorRule.BeforeNoun"/> beginnings; never the rendered numeral.
        /// </summary>
        /// <param name="count">The non-negative count of the amount, unit or subunit.</param>
        /// <param name="noun">The currency noun the numeral governs.</param>
        /// <returns>The junction text, ending with the noun.</returns>
        private string BuildCurrencyNounJunction(BigInteger count, string noun)
        {
            var connector = _effectiveCurrencyNounConnector;
            if (connector is null) return noun;

            string value = connector.Default;
            string? nounSeparator = connector.DefaultNounSeparator;
            int best = 0;
            int? terminalScale = null;
            bool terminalScaleKnown = false;
            foreach (var rule in connector.Substitutions)
            {
                // Strictly greater: at equal specificity the rule declared first keeps its place.
                int specificity = rule.Specificity;
                if (specificity <= best) continue;
                if (rule.TerminalScales is not null)
                {
                    if (!terminalScaleKnown)
                    {
                        terminalScale = GetTerminalScaleIndex(count);
                        terminalScaleKnown = true;
                    }
                    if (terminalScale is not int scale || !rule.TerminalScales.Contains((long)scale)) continue;
                }
                if (rule.NumberRange is not null
                    && !rule.NumberRange.Contains(rule.NumberModulo is long modulo ? BigInteger.Remainder(count, modulo) : count))
                    continue;
                if (rule.BeforeNoun.Count > 0 && !BeginsWithAny(noun, rule.BeforeNoun)) continue;
                value = rule.Value;
                nounSeparator = rule.NounSeparator;
                best = specificity;
            }
            return value.Length == 0 ? noun : value + (nounSeparator ?? Separator) + noun;

            static bool BeginsWithAny(string text, IReadOnlyList<string> prefixes)
            {
                foreach (string prefix in prefixes)
                    if (text.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                        return true;
                return false;
            }
        }

        /// <summary>
        /// Determines on which scale noun the cardinal of <paramref name="number"/> ends, from its group structure and
        /// not from its text (NTS-51): the scale of its lowest non-zero group, the groups being cut exactly as
        /// <see cref="ConvertRaw"/> cuts them (<see cref="GroupPattern"/> widths, <see cref="NumberScale.PairedScalesFrom"/>
        /// pairs read as one group at their named scale). This is the terminal scale, not the highest one: 2 000 000 ends
        /// on scale 2, 2 500 000 on scale 1, 2 000 001 on no scale.
        /// </summary>
        /// <param name="number">The non-negative value.</param>
        /// <returns>
        /// The scale index, at least 1, or <see langword="null"/> when the numeral ends on an ordinary group: zero, a
        /// non-zero units group, a whole-number exception (a literal whose structure is not known), a scale rendered
        /// without a noun, or a language placing the multiplier after the scale noun (the multiplier then ends the
        /// numeral).
        /// </returns>
        internal int? GetTerminalScaleIndex(BigInteger number)
        {
            if (number.Sign <= 0 || ScaleMultiplierPosition == ScaleMultiplierPosition.AfterScale) return null;
            if (number <= long.MaxValue && Exceptions.ContainsKey((long)number)) return null;

            int groupNumber = 0;
            BigInteger remaining = number;
            while (true)
            {
                BigInteger groupValue = _groupDivisors[Math.Min(groupNumber, _groupDivisors.Length - 1)];
                bool paired = Scale.PairedScalesFrom is int pairedFrom && groupNumber >= pairedFrom && ((groupNumber - pairedFrom) & 1) == 0;
                BigInteger multiplierDivisor = paired
                    ? groupValue * _groupDivisors[Math.Min(groupNumber + 1, _groupDivisors.Length - 1)]
                    : groupValue;
                var group = remaining % multiplierDivisor;
                if (!group.IsZero)
                {
                    if (groupNumber == 0) return null;
                    string noun = ResolveScaleWord(groupNumber, (long)group, _defaultVariantQuery).Word;
                    return string.IsNullOrWhiteSpace(noun) ? null : groupNumber;
                }
                remaining /= multiplierDivisor;
                groupNumber += paired ? 2 : 1;
            }
        }

        /// <summary>
        /// Validates the currency terminal-scale connector and its scales (see
        /// <see cref="NumberToStringConverterOptions.CurrencyTerminalScaleConnector"/>).
        /// </summary>
        /// <param name="connector">The connector, or <see langword="null"/>.</param>
        /// <param name="scales">The range expression of the scales, or <see langword="null"/>.</param>
        /// <returns>The connector and the parsed scales, both <see langword="null"/> when none is configured.</returns>
        /// <exception cref="ArgumentException">
        /// Only one of the two is set, the connector is empty or white space, or the expression is malformed, covers no
        /// scale or covers a value below 1.
        /// </exception>
        private static (string? Connector, IntRange<long>? Scales) CompileCurrencyTerminalScales(string? connector, string? scales)
        {
            if (connector is null && scales is null) return (null, null);
            if (connector is null || scales is null)
                throw new ArgumentException(
                    "CurrencyTerminalScaleConnector and CurrencyTerminalScales must be set together.",
                    nameof(NumberToStringConverterOptions.CurrencyTerminalScaleConnector));
            if (string.IsNullOrWhiteSpace(connector))
                throw new ArgumentException("CurrencyTerminalScaleConnector must not be empty or white space.",
                    nameof(NumberToStringConverterOptions.CurrencyTerminalScaleConnector));
            // Shared with the ordinal rules: unparsable, or covering a value below 1 (scale 0 has no noun), is rejected.
            var range = ParseRuleRange(scales, $"CurrencyTerminalScales \"{scales}\"", nameof(NumberToStringConverterOptions.CurrencyTerminalScales));
            if (IsEmptyRange(range))
                throw new ArgumentException($"CurrencyTerminalScales \"{scales}\": the range covers no scale.",
                    nameof(NumberToStringConverterOptions.CurrencyTerminalScales));
            return (connector, range);
        }

        /// <summary>
        /// Determines the currency noun connector actually applied (NTS-52): the configured
        /// <see cref="NumberToStringConverterOptions.CurrencyNounConnector"/>, or the one equivalent to the legacy
        /// terminal-scale shorthand (an empty default and one substitution on its scales, with the standard separator).
        /// The two models are never mixed.
        /// </summary>
        /// <param name="configured">The configured connector, or <see langword="null"/>.</param>
        /// <param name="legacyConnector">The validated legacy connector, or <see langword="null"/>.</param>
        /// <param name="legacyScales">The validated legacy scales, or <see langword="null"/>.</param>
        /// <returns>The effective connector, or <see langword="null"/> when none is configured.</returns>
        /// <exception cref="ArgumentException">Both the connector and the legacy shorthand are configured.</exception>
        private static CurrencyNounConnector? CompileCurrencyNounConnector(
            CurrencyNounConnector? configured, string? legacyConnector, IntRange<long>? legacyScales)
        {
            if (legacyConnector is null) return configured;
            if (configured is not null)
                throw new ArgumentException(
                    "CurrencyNounConnector and the legacy CurrencyTerminalScaleConnector/CurrencyTerminalScales cannot be " +
                    "combined: declare the terminal-scale connector as a substitution of the noun connector.",
                    nameof(NumberToStringConverterOptions.CurrencyNounConnector));
            return new CurrencyNounConnector(substitutions: [new CurrencyNounConnectorRule(legacyConnector, terminalScales: legacyScales)]);
        }

        /// <summary>Validates and snapshots the currency numeral replacements (see <see cref="CurrencyReplacements"/>).</summary>
        /// <param name="rules">The configured rules, or <see langword="null"/>.</param>
        /// <returns>The immutable snapshot.</returns>
        /// <exception cref="ArgumentException">A rule is <see langword="null"/> or declares <c>onScale</c>/<c>onValue</c>.</exception>
        private static ImmutableArray<CurrencyReplacementRule> CompileCurrencyReplacements(IReadOnlyList<CurrencyReplacementRule>? rules)
        {
            if (rules is null || rules.Count == 0) return [];
            CurrencyReplacementRule[] snapshot = [.. rules];
            foreach (var rule in snapshot)
            {
                if (rule is null)
                    throw new ArgumentException("Currency replacements must not be null.", nameof(NumberToStringConverterOptions.CurrencyReplacements));
                if (rule.Replacement.OnScale is not null || rule.Replacement.OnValue is not null)
                    throw new ArgumentException(
                        $"Currency replacement '{rule.Replacement.OldValue}' declares onScale/onValue, which have no meaning on a " +
                        "finished currency numeral.", nameof(NumberToStringConverterOptions.CurrencyReplacements));
            }
            return [.. snapshot];
        }

        /// <summary>
        /// Validates the source groups dictionary before it is materialised into an immutable snapshot,
        /// so that null entries, structural gaps, and duplicate digit values produce precise diagnostics
        /// rather than NullReferenceException or ArgumentException from LINQ.
        /// </summary>
        private static void ValidateGroupsSource(IReadOnlyDictionary<int, DigitListType> src, string paramName)
        {
            if (src.Count == 0)
                throw new ArgumentException("Groups must contain at least one group.", paramName);

            var groupKeys = src.Keys.OrderBy(k => k).ToList();
            if (groupKeys[0] != 1)
                throw new ArgumentException(
                    $"Group keys must start at 1; the smallest key is {groupKeys[0]}.", paramName);
            for (int gi = 1; gi < groupKeys.Count; gi++)
                if (groupKeys[gi] != groupKeys[gi - 1] + 1)
                    throw new ArgumentException(
                        $"Group keys must form a contiguous sequence; gap between {groupKeys[gi - 1]} and {groupKeys[gi]}.",
                        paramName);
            int maxGroupKey = groupKeys[groupKeys.Count - 1];
            if (maxGroupKey > _decimalPowersOfTen.Length)
                throw new ArgumentException(
                    $"The maximum group key ({maxGroupKey}) exceeds the maximum supported by this library ({_decimalPowersOfTen.Length}).", paramName);

            foreach (var (key, digitList) in src)
            {
                if (digitList is null)
                    throw new ArgumentException($"Group {key} has a null DigitListType.", paramName);
                if (digitList.Digits is null)
                    throw new ArgumentException($"Group {key} has a null Digits list.", paramName);
                if (digitList.Digits.Count == 0)
                    throw new ArgumentException($"Group {key} has no digit definitions.", paramName);

                var digitValues = new HashSet<long>();
                for (int i = 0; i < digitList.Digits.Count; i++)
                {
                    var dt = digitList.Digits[i];
                    if (dt is null)
                        throw new ArgumentException(
                            $"Group {key} has a null DigitType at index {i}.", paramName);
                    if (!digitValues.Add(dt.Digit))
                        throw new ArgumentException(
                            $"Group {key} has duplicate digit value {dt.Digit}.", paramName);
                    if (dt.OrdinalBaseString != null && string.IsNullOrWhiteSpace(dt.OrdinalBaseString))
                        throw new ArgumentException(
                            $"Group {key} digit {dt.Digit} has an empty ordinalBaseString; omit the attribute to keep the standalone form.", paramName);
                }
            }
        }

        // Powers of ten from 10^0 to 10^18, computed with exact decimal arithmetic.
        private static readonly long[] _decimalPowersOfTen =
        [
            1L, 10L, 100L, 1_000L, 10_000L, 100_000L, 1_000_000L, 10_000_000L,
            100_000_000L, 1_000_000_000L, 10_000_000_000L, 100_000_000_000L,
            1_000_000_000_000L, 10_000_000_000_000L, 100_000_000_000_000L,
            1_000_000_000_000_000L, 10_000_000_000_000_000L, 100_000_000_000_000_000L,
            1_000_000_000_000_000_000L,
        ];

        /// <inheritdoc cref="INumberToStringConverter.ConvertYear(int)"/>
        public string ConvertYear(int year) => ConvertYear(year, []);

        /// <inheritdoc cref="INumberToStringConverter.ConvertYear(int, string[])"/>
        public string ConvertYear(int year, params string[] variants)
        {
            if (year == int.MinValue)
                throw new ArgumentOutOfRangeException(nameof(year),
                    "int.MinValue cannot be converted because its absolute value exceeds int.MaxValue.");
            bool isNegative = year < 0;
            // Use long to safely compute abs of any int value including int.MinValue+1..int.MaxValue.
            int abs = (int)Math.Abs((long)year);

            string body = BuildYearFragment(abs, variants);

            if (isNegative && _yearFormat?.BeforeChristSuffix != null)
                return FinalizePhrase(body + Separator + _yearFormat.BeforeChristSuffix);
            return FinalizePhrase(body, isNegative);
        }

        /// <summary>Builds an unsigned, unfinalized year phrase from cardinal fragments.</summary>
        /// <param name="year">The non-negative year to render.</param>
        /// <param name="variants">The variants applied to numeric fragments.</param>
        /// <returns>The unfinalized year phrase.</returns>
        private string BuildYearFragment(int year, string[] variants)
        {
            string body;
            if (_yearFormat?.SplitRanges?.Contains(year) == true)
            {
                int centuries = year / 100;
                int remainder = year % 100;

                if (remainder == 0 && _yearFormat.HundredWord != null)
                    body = BuildCardinalFragment(centuries, variants) + Separator + _yearFormat.HundredWord;
                else if (remainder is > 0 and < 10 && _yearFormat.ZeroConnector != null)
                    body = BuildCardinalFragment(centuries, variants) + Separator + _yearFormat.ZeroConnector + Separator + BuildCardinalFragment(remainder, variants);
                else
                    body = BuildCardinalFragment(centuries, variants) + Separator + BuildCardinalFragment(remainder, variants);
            }
            else
            {
                body = BuildCardinalFragment(year, variants);
            }
            return body;
        }

        /// <inheritdoc cref="INumberToStringConverter.ConvertFraction(BigInteger, BigInteger, string[])"/>
        public string ConvertFraction(BigInteger numerator, BigInteger denominator, params string[] variants)
        {
            if (denominator == BigInteger.Zero)
                throw new ArgumentOutOfRangeException(nameof(denominator), "Denominator must not be zero.");

            // Normalize: ensure denominator is positive; move sign to numerator.
            if (denominator < BigInteger.Zero)
            {
                numerator = BigInteger.Negate(numerator);
                denominator = BigInteger.Negate(denominator);
            }

            bool isNegative = numerator.Sign < 0;
            string phrase = BuildFractionText(BigInteger.Abs(numerator), denominator, allowFractionNames: true, variants);
            return FinalizePhrase(phrase, isNegative);
        }

        /// <inheritdoc cref="INumberToStringConverter.ConvertFraction(int, int, string[])"/>
        public string ConvertFraction(int numerator, int denominator, params string[] variants)
            => ConvertFraction((BigInteger)numerator, (BigInteger)denominator, variants);

        /// <inheritdoc cref="INumberToStringConverter.ConvertFraction(long, long, string[])"/>
        public string ConvertFraction(long numerator, long denominator, params string[] variants)
            => ConvertFraction((BigInteger)numerator, (BigInteger)denominator, variants);

        /// <summary>
        /// Converts a multiplier to its spoken form (e.g. 2 → "twice", 3 → "trois fois").
        /// Named forms are looked up from the configuration; unnamed forms append <see cref="MultiplicativeSuffix"/>
        /// to the cardinal. Throws <see cref="NotSupportedException"/> when the language has no multiplicative configuration.
        /// </summary>
        public string ConvertMultiplicative(int multiplier, params string[] variants)
        {
            if (!SupportsMultiplicative)
                throw new NotSupportedException($"Language '{LanguageIdentifier}' has no multiplicative configuration.");
            var query = BuildVariantQuery(variants);
            BigInteger magnitude = BigInteger.Abs((BigInteger)multiplier);
            // Same order as the cardinal pipeline (variant rules, raw adjustment, end triggers); the forced groups of
            // the cardinal are shielded from both caller passes, the adjustment seeing the plain text in between.
            var shielded = Multiplicatives.ContainsKey(multiplier) || magnitude.IsZero ? null : NewShieldedGroups();
            string raw = Multiplicatives.TryGetValue(multiplier, out var named)
                ? named
                : (magnitude.IsZero ? Zero : ConvertRaw(magnitude, query, shielded)) + (MultiplicativeSuffix ?? string.Empty);
            raw = ApplyCardinalPostProcessing(raw, magnitude, query, shielded);
            string final = LanguageSpecifics.FinalizeWriting(LanguageIdentifier, raw);
            return multiplier < 0 ? Minus.Replace("*", final) : final;
        }

        /// <summary>
        /// Renders one time-unit fragment: the selector chooses a lexical form key from the
        /// effective variant query, that key resolves to the unit word via <see cref="TimeUnitDefinition.Forms"/>,
        /// and (unless <see cref="TimeUnitDefinition.Count1Form"/> applies) the numeral is built with
        /// the same effective query so <see cref="ForcedVariantSet"/> and lexical form selection
        /// compose without leaking into each other's concerns.
        /// </summary>
        /// <param name="count">The unit's count (hours, minutes, or seconds).</param>
        /// <param name="unit">The resolved time-unit definition.</param>
        /// <param name="variants">The caller-supplied variants for the numeral.</param>
        /// <param name="constituentDescription">Identifies the unit in diagnostics, e.g. <c>"TimeUnits[hour]"</c>.</param>
        private string FormatTimeUnit(int count, TimeUnitDefinition unit, string[] variants, string constituentDescription)
            => FormatTimeUnit(count, unit, BuildVariantQuery(variants), ForcedVariantSet.Empty, constituentDescription);

        /// <summary>Renders a time unit from a resolved caller query and an optional contextual forcing.</summary>
        /// <param name="count">The unit count.</param>
        /// <param name="unit">The resolved time-unit definition.</param>
        /// <param name="baseQuery">The caller query, including language defaults.</param>
        /// <param name="contextualForcedVariants">More-specific constraints applied after the unit constraints.</param>
        /// <param name="constituentDescription">The diagnostic constituent name.</param>
        /// <returns>The unfinalized time-unit fragment.</returns>
        private string FormatTimeUnit(
            int count,
            TimeUnitDefinition unit,
            IReadOnlyDictionary<string, string> baseQuery,
            ForcedVariantSet contextualForcedVariants,
            string constituentDescription)
        {
            var query = contextualForcedVariants.Overlay(unit.ForcedVariants.Overlay(baseQuery));
            string formKey = unit.Selector.SelectForm(new LexicalFormContext(count, query));
            if (!unit.Forms.TryGetForm(formKey, out string? word))
                throw new NumberToStringConfigurationException("UNTS007", LanguageIdentifier, constituentDescription,
                    $"Language '{LanguageIdentifier}', {constituentDescription}: lexical form selector returned " +
                    $"unknown form key '{formKey}'. Available forms: {string.Join(", ", unit.Forms.Keys)}.");

            // Count1Form is a legacy literal override for ordinary time-unit calls. A contextual
            // forcing is more specific and must render the numeral through the grammatical query;
            // otherwise a ClockTime rule could never override a count-one form.
            if (count == 1 && unit.Count1Form != null && contextualForcedVariants.IsEmpty)
                return unit.Count1Form + Separator + word;

            return BuildCardinalFragment(count, query) + Separator + word;
        }

        /// <summary>Throws when this converter has no effective ordinal implementation.</summary>
        private void EnsureOrdinalSupported()
        {
            if (!SupportsOrdinals)
                throw new NotSupportedException($"Language '{LanguageIdentifier}' does not support ordinal conversion.");
        }

        /// <summary>Validates and snapshots idiomatic clock-time options into a source-hour/minute lookup.</summary>
        private (ClockTimeFormatOptions? Options, ImmutableArray<CompiledClockTimeRule?> Rules) CompileClockTime(ClockTimeFormatOptions? options)
        {
            if (options == null)
                return (null, ImmutableArray<CompiledClockTimeRule?>.Empty);
            if (options.Step <= 0 || options.Step > 60)
                throw new ArgumentOutOfRangeException(nameof(options), "ClockTime.Step must be between 1 and 60 minutes.");
            if (60 % options.Step != 0)
                throw new ArgumentException("ClockTime.Step must divide 60 so rounded minute positions repeat consistently every hour.", nameof(options));
            if (options.HourCycle is not (12 or 24))
                throw new ArgumentOutOfRangeException(nameof(options), "ClockTime.HourCycle must be either 12 or 24.");
            if (options.Rules == null)
                throw new ArgumentException("ClockTime.Rules must not be null.", nameof(options));

            var lookup = new CompiledClockTimeRule?[24 * 60];
            var snapshots = new List<ClockTimeRule>();
            var compiledRules = new List<(int Index, CompiledClockTimeRule Rule, int[] Minutes)>();
            var permitted = new IntRange<int>("0-59");
            for (int index = 0; index < options.Rules.Count; index++)
            {
                var rule = options.Rules[index] ?? throw new ArgumentException($"ClockTime.Rules[{index}] must not be null.", nameof(options));
                if (rule.Range == null)
                    throw new ArgumentException($"ClockTime.Rules[{index}].Range must not be null.", nameof(options));
                if (!Enum.IsDefined(rule.HourForm))
                    throw new ArgumentOutOfRangeException(nameof(options), $"ClockTime rule range '{rule.Range}' has unsupported hourForm value '{rule.HourForm}'.");
                if (rule.HourForm == ClockHourForm.TimeUnit && !_timeUnits.ContainsKey("hour"))
                    throw new ArgumentException($"ClockTime rule range '{rule.Range}' uses hourForm 'timeUnit', but no 'hour' entry exists in TimeUnits.", nameof(options));
                if (rule.HourForm == ClockHourForm.Ordinal && !SupportsOrdinals)
                    throw new ArgumentException($"ClockTime rule range '{rule.Range}' uses hourForm 'ordinal', but ordinal conversion is not configured.", nameof(options));
                if (rule.AmountDirection.HasValue && !Enum.IsDefined(rule.AmountDirection.Value))
                    throw new ArgumentOutOfRangeException(nameof(options), $"ClockTime rule range '{rule.Range}' has unsupported amountDirection value '{rule.AmountDirection}'.");
                string? outside = (rule.Range - permitted).ToString();
                if (rule.Range.Contains(-1) || rule.Range.Contains(60) || outside is { Length: > 0 })
                    throw new ArgumentOutOfRangeException(nameof(options), $"ClockTime rule range '{rule.Range}' contains minute positions outside 0..59{(string.IsNullOrEmpty(outside) ? "." : $": {outside}.")}");
                var minutes = Enumerable.Range(0, 60).Where(rule.Range.Contains).ToArray();
                if (minutes.Length == 0)
                    throw new ArgumentException($"ClockTime rule range '{rule.Range}' is empty.", nameof(options));
                if (minutes.Any(m => m % options.Step != 0))
                    throw new ArgumentException($"ClockTime rule range '{rule.Range}' contains a minute position not aligned to step {options.Step}.", nameof(options));
                int minimumDisplayHour = options.HourCycle == 12 ? 1 : 0;
                int maximumDisplayHour = options.HourCycle == 12 ? 12 : 23;
                int[]? displayHours = rule.DisplayHourRange == null
                    ? null
                    : Enumerable.Range(minimumDisplayHour, maximumDisplayHour - minimumDisplayHour + 1)
                        .Where(rule.DisplayHourRange.Contains).ToArray();
                if (rule.DisplayHourRange != null)
                {
                    var permittedHours = new IntRange<int>($"{minimumDisplayHour}-{maximumDisplayHour}");
                    string? outsideHours = (rule.DisplayHourRange - permittedHours).ToString();
                    if (rule.DisplayHourRange.Contains(minimumDisplayHour - 1)
                        || rule.DisplayHourRange.Contains(maximumDisplayHour + 1)
                        || outsideHours is { Length: > 0 })
                        throw new ArgumentOutOfRangeException(nameof(options), $"ClockTime rule range '{rule.Range}' has displayHourRange '{rule.DisplayHourRange}' outside {minimumDisplayHour}..{maximumDisplayHour}.");
                    if (displayHours!.Length == 0)
                        throw new ArgumentException($"ClockTime rule range '{rule.Range}' has an empty displayHourRange.", nameof(options));
                }
                if (string.IsNullOrWhiteSpace(rule.Pattern))
                    throw new ArgumentException($"ClockTime rule range '{rule.Range}' has an empty pattern.", nameof(options));
                ValidateClockPattern(rule.Pattern, rule.Range.ToString() ?? string.Empty);
                if (rule.SpecialHourPattern is { } specialHourPattern)
                {
                    if (string.IsNullOrWhiteSpace(specialHourPattern))
                        throw new ArgumentException($"ClockTime rule range '{rule.Range}' has an empty specialHourPattern.", nameof(options));
                    ValidateClockPattern(specialHourPattern, rule.Range.ToString() ?? string.Empty);
                }
                bool usesAmount = rule.Pattern.Contains("{amount}", StringComparison.Ordinal);
                bool usesHour = rule.Pattern.Contains("{hour}", StringComparison.Ordinal);
                if (rule.SpecialHourPattern != null
                    && (usesAmount != rule.SpecialHourPattern.Contains("{amount}", StringComparison.Ordinal)
                        || usesHour != rule.SpecialHourPattern.Contains("{hour}", StringComparison.Ordinal)))
                    throw new ArgumentException($"ClockTime rule range '{rule.Range}' pattern and specialHourPattern must use the same placeholders.", nameof(options));
                ForcedVariantSet hourForced = rule.HourForcedVariants
                    ?? throw new ArgumentException($"ClockTime rule range '{rule.Range}' HourForcedVariants must not be null.", nameof(options));
                ForcedVariantSet amountForced = rule.AmountForcedVariants
                    ?? throw new ArgumentException($"ClockTime rule range '{rule.Range}' AmountForcedVariants must not be null.", nameof(options));
                hourForced = CanonicalizeForcedVariants(hourForced, $"ClockTime[{rule.Range}].HourForcedVariants");
                amountForced = CanonicalizeForcedVariants(amountForced, $"ClockTime[{rule.Range}].AmountForcedVariants");
                if (!usesHour && !hourForced.IsEmpty)
                    throw new ArgumentException($"ClockTime rule range '{rule.Range}' forces hour variants but does not use {{hour}}.", nameof(options));
                if (!usesAmount && !amountForced.IsEmpty)
                    throw new ArgumentException($"ClockTime rule range '{rule.Range}' forces amount variants but does not use {{amount}}.", nameof(options));
                if (rule.AmountReference is < 0 or > 60)
                    throw new ArgumentOutOfRangeException(nameof(options), $"ClockTime rule range '{rule.Range}' amountReference must be between 0 and 60.");
                if (usesAmount != (rule.AmountReference.HasValue && rule.AmountDirection.HasValue))
                    throw new ArgumentException($"ClockTime rule range '{rule.Range}' must configure both amountReference and amountDirection exactly when its pattern uses {{amount}}.", nameof(options));
                if (!usesAmount && (rule.AmountReference.HasValue || rule.AmountDirection.HasValue))
                    throw new ArgumentException($"ClockTime rule range '{rule.Range}' configures an unused amount reference or direction.", nameof(options));
                if (usesAmount && minutes.Any(m => CalculateClockAmount(m, rule.AmountReference!.Value, rule.AmountDirection!.Value) < 0))
                    throw new ArgumentException($"ClockTime rule range '{rule.Range}' produces a negative amount.", nameof(options));

                var rangeSnapshot = new IntRange<int>(string.Join(",", minutes));
                var displayHourRangeSnapshot = displayHours == null
                    ? null
                    : new IntRange<int>(string.Join(",", displayHours));
                var snapshot = rule with
                {
                    Range = rangeSnapshot,
                    DisplayHourRange = displayHourRangeSnapshot,
                    HourForcedVariants = hourForced,
                    AmountForcedVariants = amountForced,
                };
                snapshots.Add(snapshot);
                var compiled = new CompiledClockTimeRule(
                    snapshot,
                    ClockPatternFormatBuilder.Create<Func<string, string, string>>(snapshot.Pattern, "hour", "amount"),
                    snapshot.SpecialHourPattern == null
                        ? null
                        : ClockPatternFormatBuilder.Create<Func<string, string, string>>(snapshot.SpecialHourPattern, "hour", "amount"));
                compiledRules.Add((index, compiled, minutes));
            }
            var matchedRules = new bool[compiledRules.Count];
            foreach (var candidate in compiledRules)
            {
                foreach (int sourceHour in Enumerable.Range(0, 24))
                {
                    int displayHour = ProjectClockDisplayHour(sourceHour, candidate.Rule.Rule.HourOffset, options.HourCycle);
                    if (candidate.Rule.Rule.DisplayHourRange?.Contains(displayHour) == false)
                        continue;
                    foreach (int minute in candidate.Minutes)
                    {
                        int position = sourceHour * 60 + minute;
                        if (lookup[position] is { } previous)
                            throw new ArgumentException($"ClockTime rules '{previous.Rule.Range}' and '{candidate.Rule.Rule.Range}' overlap/conflict at source hour {sourceHour}, minute {minute}.", nameof(options));
                        lookup[position] = candidate.Rule;
                        matchedRules[candidate.Index] = true;
                    }
                }
            }
            for (int index = 0; index < matchedRules.Length; index++)
                if (!matchedRules[index])
                    throw new ArgumentException($"ClockTime.Rules[{index}] cannot match any source hour and reachable minute.", nameof(options));
            foreach (int sourceHour in Enumerable.Range(0, 24))
                foreach (int minute in Enumerable.Range(0, 60).Where(m => m % options.Step == 0))
                    if (lookup[sourceHour * 60 + minute] == null)
                        throw new ArgumentException($"ClockTime has no rule for source hour {sourceHour}, minute {minute}.", nameof(options));

            return (new ClockTimeFormatOptions { Step = options.Step, HourCycle = options.HourCycle, Rules = snapshots.ToArray() }, [.. lookup]);
        }

        /// <summary>Applies a candidate rule's offset and projects its reference hour into the configured cycle.</summary>
        private static int ProjectClockDisplayHour(int sourceHour, int hourOffset, int hourCycle)
        {
            int normalizedOffset = hourOffset % 24;
            int referenceHour24 = (sourceHour + normalizedOffset + 24) % 24;
            return hourCycle == 12
                ? (referenceHour24 == 0 ? 12 : ((referenceHour24 - 1) % 12) + 1)
                : referenceHour24;
        }

        /// <summary>Validates that a clock pattern contains only supported, balanced placeholders.</summary>
        private static void ValidateClockPattern(string pattern, string range)
        {
            string stripped = Regex.Replace(pattern, "\\{(?:hour|amount)\\}", string.Empty);
            if (stripped.Contains('{') || stripped.Contains('}'))
                throw new ArgumentException($"ClockTime rule range '{range}' contains an unknown or unbalanced placeholder. Allowed tokens: {{hour}}, {{amount}}.");
        }

        /// <summary>Calculates a non-finalized minute amount relative to its configured reference.</summary>
        private static int CalculateClockAmount(int minute, int reference, ClockAmountDirection direction)
            => direction == ClockAmountDirection.Before ? reference - minute : minute - reference;

        /// <inheritdoc cref="INumberToStringConverter.Convert(TimeSpan, string[])"/>
        public string Convert(TimeSpan duration, params string[] variants)
        {
            if (!SupportsTimeConversion)
                throw new NotSupportedException($"Language '{LanguageIdentifier}' has no <TimeUnits> configuration.");

            if (duration == TimeSpan.MinValue)
                throw new ArgumentOutOfRangeException(nameof(duration),
                    "TimeSpan.MinValue cannot be converted because its negation overflows.");
            var abs = duration < TimeSpan.Zero ? -duration : duration;
            return FinalizePhrase(BuildDurationFragment(abs, variants), duration < TimeSpan.Zero);
        }

        /// <summary>Builds an unfinalized phrase for a non-negative duration.</summary>
        /// <param name="duration">The non-negative duration to render.</param>
        /// <param name="variants">The variants applied to numeric fragments.</param>
        /// <returns>The assembled duration phrase.</returns>
        private string BuildDurationFragment(TimeSpan duration, string[] variants)
        {
            var parts = new List<string>();
            int totalHours = (int)(duration.Days * 24 + duration.Hours);

            if (totalHours > 0)
            {
                if (!_timeUnits.TryGetValue("hour", out var h))
                    throw new InvalidOperationException(
                        $"Language '{LanguageIdentifier}' has a non-zero hours component but no 'hour' unit configured in <TimeUnits>.");
                parts.Add(FormatTimeUnit(totalHours, h, variants, "TimeUnits[hour]"));
            }
            if (duration.Minutes > 0)
            {
                if (!_timeUnits.TryGetValue("minute", out var m))
                    throw new InvalidOperationException(
                        $"Language '{LanguageIdentifier}' has a non-zero minutes component but no 'minute' unit configured in <TimeUnits>.");
                parts.Add(FormatTimeUnit(duration.Minutes, m, variants, "TimeUnits[minute]"));
            }
            if (duration.Seconds > 0)
            {
                if (!_timeUnits.TryGetValue("second", out var s))
                    throw new InvalidOperationException(
                        $"Language '{LanguageIdentifier}' has a non-zero seconds component but no 'second' unit configured in <TimeUnits>.");
                parts.Add(FormatTimeUnit(duration.Seconds, s, variants, "TimeUnits[second]"));
            }

            string body = parts.Count > 0 ? string.Join(Separator, parts) : Zero;
            return body;
        }

        /// <inheritdoc cref="INumberToStringConverter.Convert(TimeOnly, string[])"/>
        public string Convert(TimeOnly time, params string[] variants)
            => Convert(time, true, variants);

        /// <inheritdoc cref="INumberToStringConverter.Convert(TimeOnly, bool, string[])"/>
        public string Convert(TimeOnly time, bool replaceSpecialHours, params string[] variants)
        {
            if (!SupportsTimeConversion)
                throw new NotSupportedException($"Language '{LanguageIdentifier}' has no <TimeUnits> configuration.");

            return FinalizePhrase(BuildTimeFragment(time, replaceSpecialHours, variants));
        }

        /// <inheritdoc cref="INumberToStringConverter.ConvertClockTime(TimeOnly, string[])"/>
        public string ConvertClockTime(TimeOnly time, params string[] variants)
            => ConvertClockTime(time, new ClockTimeConversionOptions(), variants);

        /// <inheritdoc cref="INumberToStringConverter.ConvertClockTime(TimeOnly, ClockTimeConversionOptions, IEnumerable{string})"/>
        public string ConvertClockTime(TimeOnly time, ClockTimeConversionOptions options, IEnumerable<string> variants)
        {
            ArgumentNullException.ThrowIfNull(options);
            ArgumentNullException.ThrowIfNull(variants);
            EnsureClockTimeSupported();
            string[] variantArray = [.. variants];
            long roundedTicks = RoundClockTicks(time.Ticks);
            var rounded = new TimeOnly(roundedTicks % TimeSpan.TicksPerDay);
            return FinalizePhrase(BuildClockTimeFragment(rounded, options.ReplaceSpecialHours, variantArray));
        }

        /// <summary>Rounds ticks since midnight to the configured minute step, with exact ties rounded forward.</summary>
        private long RoundClockTicks(long ticks)
        {
            long quantum = _clockTime!.Step * TimeSpan.TicksPerMinute;
            return ((ticks + quantum / 2) / quantum) * quantum;
        }

        /// <summary>Builds an idiomatic, unfinalized clock-time fragment from an already rounded value.</summary>
        private string BuildClockTimeFragment(TimeOnly rounded, bool replaceSpecialHours, string[] variants)
        {
            CompiledClockTimeRule compiledRule = _clockRules[rounded.Hour * 60 + rounded.Minute]
                ?? throw new InvalidOperationException("The validated clock-time lookup is incomplete.");
            ClockTimeRule rule = compiledRule.Rule;
            var baseQuery = BuildVariantQuery(variants);
            var hourQuery = rule.HourForcedVariants.Overlay(baseQuery);
            var amountQuery = rule.AmountForcedVariants.Overlay(baseQuery);
            int offset = rule.HourOffset % 24;
            int referenceHour24 = (rounded.Hour + offset + 24) % 24;
            string hourText;
            SpecialHourRule? special = null;
            bool specialHourApplied = replaceSpecialHours
                && _specialHours.TryGetValue(referenceHour24, out special)
                && (special.WholeHour || rounded.Minute == 0);
            if (specialHourApplied)
                hourText = special!.Value;
            else
            {
                int displayHour = ProjectClockDisplayHour(rounded.Hour, rule.HourOffset, _clockTime!.HourCycle);
                hourText = rule.HourForm switch
                {
                    ClockHourForm.Cardinal => BuildCardinalFragment(displayHour, hourQuery),
                    ClockHourForm.Ordinal => OrdinalPrefix + BuildOrdinalFragment(
                        displayHour, variants, hourQuery, variants.Length > 0 || !rule.HourForcedVariants.IsEmpty),
                    ClockHourForm.TimeUnit when _timeUnits.TryGetValue("hour", out var unit)
                        => FormatTimeUnit(displayHour, unit, baseQuery, rule.HourForcedVariants, "TimeUnits[hour]"),
                    ClockHourForm.TimeUnit => throw new InvalidOperationException($"Language '{LanguageIdentifier}' has no 'hour' unit configured in <TimeUnits>."),
                    _ => throw new InvalidOperationException($"Unsupported clock hour form '{rule.HourForm}'."),
                };
            }
            string amountText = string.Empty;
            if (rule.AmountReference.HasValue)
            {
                int amount = CalculateClockAmount(rounded.Minute, rule.AmountReference.Value, rule.AmountDirection!.Value);
                amountText = BuildCardinalFragment(amount, amountQuery);
            }
            Func<string, string, string> formatter = specialHourApplied && compiledRule.SpecialHourFormatter != null
                ? compiledRule.SpecialHourFormatter
                : compiledRule.Formatter;
            return formatter(hourText, amountText);
        }

        /// <summary>Associates a validated public clock rule with its precompiled formatter.</summary>
        private sealed record CompiledClockTimeRule(
            ClockTimeRule Rule,
            Func<string, string, string> Formatter,
            Func<string, string, string>? SpecialHourFormatter);

        /// <summary>Compiles validated clock placeholders through the shared formatting infrastructure.</summary>
        private sealed class ClockPatternExpressionCompiler : IExpressionCompiler
        {
            /// <summary>Gets the stateless compiler instance.</summary>
            public static ClockPatternExpressionCompiler Instance { get; } = new();

            /// <summary>Resolves an already-whitelisted placeholder to its supplied parameter expression.</summary>
            public Expression CompileExpression(string content, IReadOnlyDictionary<string, Expression>? symbols = null)
            {
                if (symbols != null && symbols.TryGetValue(content, out Expression? expression))
                    return expression;
                throw new InvalidOperationException($"Unsupported clock-time placeholder expression '{content}'.");
            }

            /// <summary>Rejects standalone compilation, which clock pattern formatting never requires.</summary>
            public Expression<TDelegate> CompileExpression<TDelegate>(string content) where TDelegate : Delegate
                => throw new NotSupportedException("Clock pattern compilation requires named formatter parameters.");

            /// <summary>Rejects standalone compilation, which clock pattern formatting never requires.</summary>
            public Delegate Compile(string content)
                => throw new NotSupportedException("Clock pattern compilation requires named formatter parameters.");

            /// <summary>Rejects standalone compilation, which clock pattern formatting never requires.</summary>
            public TDelegate Compile<TDelegate>(string content) where TDelegate : Delegate
                => throw new NotSupportedException("Clock pattern compilation requires named formatter parameters.");
        }

        /// <summary>Shared compiler used once per clock rule during converter construction.</summary>
        private static readonly IStringFormatBuilder ClockPatternFormatBuilder =
            new StringFormatBuilder(ClockPatternExpressionCompiler.Instance);

        /// <summary>Throws when this converter has no idiomatic clock-time configuration.</summary>
        private void EnsureClockTimeSupported()
        {
            if (!SupportsClockTimeConversion)
                throw new NotSupportedException($"Language '{LanguageIdentifier}' has no <ClockTime> configuration.");
        }

        /// <summary>Builds an unfinalized time-of-day phrase.</summary>
        /// <param name="time">The time to render.</param>
        /// <param name="replaceSpecialHours">
        /// When <see langword="true"/>, a <see cref="SpecialHourRule"/> configured for
        /// <paramref name="time"/>'s hour (see <see cref="SpecialHours"/>) replaces the numeral
        /// hour fragment; minutes/seconds, if non-zero, are still appended as usual.
        /// </param>
        /// <param name="variants">The variants applied to numeric fragments.</param>
        /// <returns>The assembled time phrase.</returns>
        private string BuildTimeFragment(TimeOnly time, bool replaceSpecialHours, string[] variants)
        {
            var parts = new List<string>();

            // Sub-second precision is silently discarded everywhere in this method (matching
            // Convert(TimeSpan)'s documented behavior), so "exact hour" below means Minute==0 &&
            // Second==0 — not a full TimeOnly equality check, which would let an invisible
            // millisecond component flip a special hour like "noon" back to a plain numeral.
            bool specialHourApplied = false;
            if (replaceSpecialHours
                && _specialHours.TryGetValue(time.Hour, out var specialHour)
                && (specialHour.WholeHour || (time.Minute == 0 && time.Second == 0)))
            {
                parts.Add(specialHour.Value);
                specialHourApplied = true;
            }

            if (!specialHourApplied)
            {
                if (_timeUnits.TryGetValue("hour", out var h))
                    parts.Add(FormatTimeUnit(time.Hour, h, variants, "TimeUnits[hour]"));
                else if (time.Hour > 0)
                    throw new InvalidOperationException(
                        $"Language '{LanguageIdentifier}' has a non-zero hours component but no 'hour' unit configured in <TimeUnits>.");
            }

            if (time.Minute > 0)
            {
                if (!_timeUnits.TryGetValue("minute", out var m))
                    throw new InvalidOperationException(
                        $"Language '{LanguageIdentifier}' has a non-zero minutes component but no 'minute' unit configured in <TimeUnits>.");
                parts.Add(FormatTimeUnit(time.Minute, m, variants, "TimeUnits[minute]"));
            }
            if (time.Second > 0)
            {
                if (!_timeUnits.TryGetValue("second", out var s))
                    throw new InvalidOperationException(
                        $"Language '{LanguageIdentifier}' has a non-zero seconds component but no 'second' unit configured in <TimeUnits>.");
                parts.Add(FormatTimeUnit(time.Second, s, variants, "TimeUnits[second]"));
            }

            return parts.Count > 0 ? string.Join(Separator, parts) : Zero;
        }

        /// <summary>
        /// Returns the <see cref="CultureInfo"/> for <paramref name="identifier"/>,
        /// or <see langword="null"/> when the identifier is not recognised by the host platform.
        /// </summary>
        /// <remarks>
        /// Tries <c>predefinedOnly: true</c> first so that ICU-backed runtimes reject unknown
        /// tags instead of synthesising fallback cultures. When that fails, the lenient overload
        /// is used for platform-specific aliases (e.g. "EN-uk" → British English on Windows NLS).
        /// The result is accepted only if the resolved culture or one of its ancestors appears in
        /// <see cref="_knownCultureNames"/>; this prevents ICU from synthesising cultures for
        /// arbitrary strings (e.g. "XTEST", "ZZ") whose parent chain reaches the invariant
        /// culture without ever passing through a platform-registered culture.
        /// </remarks>
        private static CultureInfo? TryGetDateCultureInfo(string identifier)
        {
            try { return CultureInfo.GetCultureInfo(identifier, predefinedOnly: true); }
            catch (CultureNotFoundException) { }

            try
            {
                var culture = CultureInfo.GetCultureInfo(identifier);
                for (var c = culture; !c.Equals(CultureInfo.InvariantCulture); c = c.Parent)
                {
                    if (_knownCultureNames.Contains(c.Name))
                        return culture;
                }
                return null;
            }
            catch (CultureNotFoundException) { return null; }
        }

        private string GetMonthName(int month)
        {
            if (_dateCulture is null || month < 1)
                return month.ToString(CultureInfo.InvariantCulture);
            try
            {
                return _dateCulture.DateTimeFormat.MonthNames[month - 1];
            }
            catch (IndexOutOfRangeException)
            {
                return month.ToString(CultureInfo.InvariantCulture);
            }
        }

        /// <inheritdoc cref="INumberToStringConverter.Convert(DateOnly, string[])"/>
        public string Convert(DateOnly date, params string[] variants)
        {
            if (!SupportsDateConversion)
                throw new NotSupportedException($"Language '{LanguageIdentifier}' has no <DateFormat> configuration.");

            return FinalizePhrase(BuildDateFragment(date, variants));
        }

        /// <summary>Builds an unfinalized date phrase from date and numeric fragments.</summary>
        /// <param name="date">The date to render.</param>
        /// <param name="variants">The variants applied to numeric fragments.</param>
        /// <returns>The assembled date phrase.</returns>
        private string BuildDateFragment(DateOnly date, string[] variants)
        {
            string month = GetMonthName(date.Month);
            // _dateFirstDay overrides {ordinal-day} for day 1; _dateFirstCardinalDay overrides {cardinal-day} for day 1.
            string cardinalDay = (date.Day == 1 && _dateFirstCardinalDay != null)
                ? _dateFirstCardinalDay
                : BuildCardinalFragment(date.Day, variants);
            string ordinalDay = (date.Day == 1 && _dateFirstDay != null)
                ? _dateFirstDay
                : (SupportsOrdinals ? OrdinalPrefix + BuildOrdinalFragment(date.Day, variants) : cardinalDay);
            string year = BuildYearFragment(date.Year, variants);

            var values = new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["month"] = month,
                ["ordinal-day"] = ordinalDay,
                ["cardinal-day"] = cardinalDay,
                ["year"] = year,
            };
            var rendered = new StringBuilder();
            foreach (var segment in _datePatternSegments)
                rendered.Append(segment.Token == null ? segment.Text : values[segment.Token]);
            return rendered.ToString();
        }

        /// <summary>Parses a date pattern once so inserted values are never rescanned as tokens.</summary>
        private static ImmutableArray<DatePatternSegment> ParseDatePattern(string pattern, string languageIdentifier)
        {
            var segments = ImmutableArray.CreateBuilder<DatePatternSegment>();
            var literal = new StringBuilder();
            var allowed = new HashSet<string>(["month", "ordinal-day", "cardinal-day", "year"], StringComparer.Ordinal);
            for (int index = 0; index < pattern.Length; index++)
            {
                if (pattern[index] == '}')
                    throw new InvalidOperationException($"[{languageIdentifier}] DateFormat.Pattern has an unmatched closing brace at index {index}.");
                if (pattern[index] != '{')
                {
                    literal.Append(pattern[index]);
                    continue;
                }
                int end = pattern.IndexOf('}', index + 1);
                if (end < 0)
                    throw new InvalidOperationException($"[{languageIdentifier}] DateFormat.Pattern has an unmatched opening brace at index {index}.");
                if (literal.Length > 0)
                {
                    segments.Add(new DatePatternSegment(literal.ToString(), null));
                    literal.Clear();
                }
                string token = pattern[(index + 1)..end];
                if (!allowed.Contains(token))
                    throw new InvalidOperationException($"[{languageIdentifier}] DateFormat.Pattern contains unknown or empty token '{{{token}}}'. Allowed tokens: {string.Join(", ", allowed.Select(t => $"{{{t}}}"))}.");
                segments.Add(new DatePatternSegment(string.Empty, token));
                index = end;
            }
            if (literal.Length > 0) segments.Add(new DatePatternSegment(literal.ToString(), null));
            return segments.ToImmutable();
        }

        private sealed record DatePatternSegment(string Text, string? Token);

        /// <inheritdoc cref="INumberToStringConverter.Convert(DateTime, string[])"/>
        public string Convert(DateTime dateTime, params string[] variants)
            => Convert(dateTime, true, variants);

        /// <inheritdoc cref="INumberToStringConverter.Convert(DateTime, bool, string[])"/>
        public string Convert(DateTime dateTime, bool replaceSpecialHours, params string[] variants)
        {
            if (!SupportsDateConversion && !SupportsTimeConversion)
                throw new NotSupportedException($"Language '{LanguageIdentifier}' has no <DateFormat> or <TimeUnits> configuration.");

            string connector = _dateTimeConnector ?? Separator;

            string phrase;
            if (SupportsDateConversion && SupportsTimeConversion)
                phrase = BuildDateFragment(DateOnly.FromDateTime(dateTime), variants) + connector + BuildTimeFragment(TimeOnly.FromDateTime(dateTime), replaceSpecialHours, variants);
            else if (SupportsDateConversion)
                phrase = BuildDateFragment(DateOnly.FromDateTime(dateTime), variants);
            else
                phrase = BuildTimeFragment(TimeOnly.FromDateTime(dateTime), replaceSpecialHours, variants);
            return FinalizePhrase(phrase);
        }

        /// <inheritdoc cref="INumberToStringConverter.ConvertClockTime(DateTime, string[])"/>
        public string ConvertClockTime(DateTime dateTime, params string[] variants)
            => ConvertClockTime(dateTime, new ClockTimeConversionOptions(), variants);

        /// <inheritdoc cref="INumberToStringConverter.ConvertClockTime(DateTime, ClockTimeConversionOptions, IEnumerable{string})"/>
        public string ConvertClockTime(DateTime dateTime, ClockTimeConversionOptions options, IEnumerable<string> variants)
        {
            ArgumentNullException.ThrowIfNull(options);
            ArgumentNullException.ThrowIfNull(variants);
            EnsureClockTimeSupported();
            string[] variantArray = [.. variants];
            long roundedTimeTicks = RoundClockTicks(dateTime.TimeOfDay.Ticks);
            DateTime rounded = dateTime.Date.AddTicks(roundedTimeTicks);
            string time = BuildClockTimeFragment(TimeOnly.FromDateTime(rounded), options.ReplaceSpecialHours, variantArray);
            string phrase = SupportsDateConversion
                ? BuildDateFragment(DateOnly.FromDateTime(rounded), variantArray) + (_dateTimeConnector ?? Separator) + time
                : time;
            return FinalizePhrase(phrase);
        }

        /// <summary>
        /// Transforms a cardinal string into its ordinal form by applying word-level rules
        /// or the ordinal suffix to the last word, optionally using a variant-specific override.
        /// Before the suffix is appended, the last word's ending is rewritten by the longest
        /// matching <see cref="OrdinalStemRules"/> entry, or stripped of the removeTrailing value
        /// when no stem rule matches.
        /// </summary>
        /// <param name="cardinal">The cardinal text to transform.</param>
        /// <param name="activeVariant">The selected ordinal variant, if any.</param>
        /// <param name="formed">
        /// Receives <see langword="true"/> when a word rule or a suffix was actually applied, and
        /// <see langword="false"/> when the cardinal is returned unchanged. Reported explicitly
        /// rather than inferred by comparing strings, since a rule may legitimately reproduce
        /// the cardinal text.
        /// </param>
        /// <param name="noExplicitVariants">
        /// When <see langword="true"/>, the caller specified no variant arguments and
        /// <see cref="OrdinalWordRules"/> (explicit <c>to=</c> base rules) take priority over
        /// variant word rules, so that a dimension-default variant injected by
        /// <c>BuildVariantQuery</c> does not override an explicit base form.
        /// </param>
        /// <returns>The ordinal text, or <paramref name="cardinal"/> when nothing applies.</returns>
        private string ApplyOrdinalTransform(string cardinal, OrdinalVariantRule? activeVariant, out bool formed, bool noExplicitVariants = false)
        {
            formed = true;
            string? effectiveSuffix = activeVariant?.Suffix ?? OrdinalSuffix;
            string? effectiveRemoveTrailing = activeVariant?.RemoveTrailing ?? OrdinalRemoveTrailing;

            bool hasWordRules = (activeVariant != null && activeVariant.WordRules.Count > 0)
                                || OrdinalWordRules.Count > 0;
            if (!hasWordRules && effectiveSuffix == null)
            {
                formed = false;
                return cardinal;
            }

            int lastSpace = cardinal.LastIndexOf(' ');
            string prefix = lastSpace >= 0 ? cardinal[..(lastSpace + 1)] : "";
            string lastComponent = lastSpace >= 0 ? cardinal[(lastSpace + 1)..] : cardinal;

            // Handle hyphenated last component (e.g. "twenty-one" → "twenty-first")
            int lastHyphen = lastComponent.LastIndexOf('-');
            string hyphenPrefix = lastHyphen >= 0 ? lastComponent[..(lastHyphen + 1)] : "";
            string lastWord = lastHyphen >= 0 ? lastComponent[(lastHyphen + 1)..] : lastComponent;

            if (noExplicitVariants)
            {
                // No variants specified: explicit to= base rule takes priority over the
                // default-dimension variant word rule that BuildVariantQuery injects.
                if (OrdinalWordRules.TryGetValue(lastWord, out var baseReplacement))
                    return prefix + hyphenPrefix + baseReplacement;
                if (activeVariant?.WordRules.TryGetValue(lastWord, out var varFallback) == true)
                    return prefix + hyphenPrefix + varFallback;
            }
            else
            {
                // Variant word rules take priority over base word rules
                if (activeVariant?.WordRules.TryGetValue(lastWord, out var varReplacement) == true)
                    return prefix + hyphenPrefix + varReplacement;
                if (OrdinalWordRules.TryGetValue(lastWord, out var replacement))
                    return prefix + hyphenPrefix + replacement;
            }

            if (effectiveSuffix != null)
            {
                // The longest matching stem rule rewrites the ending; removeTrailing keeps its
                // historical behaviour only when no stem rule matches.
                if (!TryApplyOrdinalStem(lastWord, out string transformed)
                    && !string.IsNullOrEmpty(effectiveRemoveTrailing) && transformed.EndsWith(effectiveRemoveTrailing))
                    transformed = transformed[..^effectiveRemoveTrailing.Length];
                return prefix + hyphenPrefix + transformed + effectiveSuffix;
            }

            formed = false;
            return cardinal;
        }

        /// <summary>
        /// Applies the base ordinal-only replacements, then those of the selected ordinal variant, to
        /// the assembled cardinal, in declaration order and with the cardinal replacement scopes.
        /// </summary>
        /// <param name="cardinal">The assembled, variant-transformed cardinal.</param>
        /// <param name="activeVariant">The selected ordinal variant (including an injected default), if any.</param>
        /// <returns>The text handed to the ordinal transformation.</returns>
        private string ApplyOrdinalReplacements(string cardinal, OrdinalVariantRule? activeVariant)
        {
            foreach (var replacement in _ordinalReplacements)
                cardinal = ApplyVariantReplacement(cardinal, replacement);
            if (activeVariant != null)
                foreach (var replacement in activeVariant.Replacements)
                    cardinal = ApplyVariantReplacement(cardinal, replacement);
            return cardinal;
        }

        /// <summary>
        /// Validates ordinal-only replacements and snapshots them. They act on the whole assembled
        /// cardinal, so the per-group <c>onScale</c> and value <c>onValue</c> filters do not apply
        /// and are rejected rather than silently ignored.
        /// </summary>
        /// <param name="replacements">The configured replacements, or <see langword="null"/>.</param>
        /// <param name="parameterName">The options property name reported in exceptions.</param>
        /// <returns>The immutable replacements.</returns>
        /// <exception cref="ArgumentException">An entry is null or declares an <c>onScale</c>/<c>onValue</c> filter.</exception>
        private static ImmutableArray<ReplacementRule> CompileOrdinalReplacements(IReadOnlyList<ReplacementRule>? replacements, string parameterName)
        {
            if (replacements is null || replacements.Count == 0) return [];
            ReplacementRule[] snapshot = [.. replacements];
            foreach (var replacement in snapshot)
            {
                if (replacement is null)
                    throw new ArgumentException("Ordinal replacements must not be null.", parameterName);
                if (replacement.OnScale is not null || replacement.OnValue is not null)
                    throw new ArgumentException(
                        $"Ordinal replacement '{replacement.OldValue}' declares onScale/onValue, which ordinal replacements do not support.",
                        parameterName);
            }
            return [.. snapshot];
        }

        /// <summary>Rewrites the ending of <paramref name="word"/> with the longest matching ordinal stem rule.</summary>
        /// <param name="word">The last word that will receive the ordinal suffix.</param>
        /// <param name="stem">Receives the rewritten word, or <paramref name="word"/> unchanged when no rule matches.</param>
        /// <returns><see langword="true"/> when a stem rule matched.</returns>
        private bool TryApplyOrdinalStem(string word, out string stem)
        {
            // The rules are pre-sorted longest "from" first, so the first match is the most specific.
            foreach (var rule in _ordinalStemRules)
            {
                if (word.EndsWith(rule.From, StringComparison.Ordinal))
                {
                    stem = string.Concat(word.AsSpan(0, word.Length - rule.From.Length), rule.To);
                    return true;
                }
            }
            stem = word;
            return false;
        }

        /// <summary>
        /// Validates the configured ordinal stem rules and snapshots them sorted longest ending first,
        /// so that matching never depends on declaration order.
        /// </summary>
        /// <param name="rules">The configured rules, or <see langword="null"/>.</param>
        /// <param name="parameterName">The options property name reported in exceptions.</param>
        /// <returns>The immutable sorted rules.</returns>
        /// <exception cref="ArgumentException">A rule is null, has an empty <c>From</c>, a null <c>To</c>, or duplicates another rule's <c>From</c>.</exception>
        private static ImmutableArray<OrdinalStemRule> CompileOrdinalStemRules(IReadOnlyList<OrdinalStemRule>? rules, string parameterName)
        {
            if (rules is null || rules.Count == 0) return [];
            // Copy once so that the validated rules are exactly the ones kept, whatever the source collection does later.
            OrdinalStemRule[] snapshot = [.. rules];
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var rule in snapshot)
            {
                if (rule is null)
                    throw new ArgumentException("OrdinalStem rules must not be null.", parameterName);
                if (string.IsNullOrEmpty(rule.From))
                    throw new ArgumentException("An OrdinalStem rule must declare a non-empty 'from' ending.", parameterName);
                if (rule.To is null)
                    throw new ArgumentException($"OrdinalStem rule '{rule.From}' must declare a 'to' value (an empty string removes the ending).", parameterName);
                if (!seen.Add(rule.From))
                    throw new ArgumentException($"Duplicate OrdinalStem rule for ending '{rule.From}'.", parameterName);
            }
            return [.. snapshot.OrderByDescending(r => r.From.Length).ThenBy(r => r.From, StringComparer.Ordinal)];
        }

        /// <summary>
        /// Determines whether the supplied denominator represents a power of ten that can map to a configured fraction suffix.
        /// </summary>
        /// <param name="value">The denominator to inspect.</param>
        /// <param name="digits">When successful, receives the number of zero digits in the power of ten.</param>
        /// <returns><see langword="true"/> when the denominator is a power of ten; otherwise <see langword="false"/>.</returns>
        private static bool TryGetBase10FractionDigits(BigInteger value, out int digits)
        {
            digits = 0;

            if (value <= BigInteger.Zero)
            {
                return false;
            }

            BigInteger current = value;

            while (current % 10 == 0)
            {
                current /= 10;
                digits++;
            }

            return current == BigInteger.One;
        }
    }

    /// <summary>
    /// Represents the scale used for large number names (e.g., thousand, million).
    /// </summary>
    public partial class NumberScale
    {
        /// <summary>
        /// Initializes a new instance of the <see cref="NumberScale"/> class with the prefixes and metadata
        /// required to generate scale names.
        /// </summary>
        /// <param name="staticValues">The predefined scale names starting at 10³.</param>
        /// <param name="scaleSuffixes">The suffixes used to build higher-order names.</param>
        /// <param name="startIndex">The starting index applied when calculating suffixes.</param>
        /// <param name="voidGroup">The placeholder for empty groups.</param>
        /// <param name="groupSeparator">The separator inserted between prefix segments.</param>
        /// <param name="scale0Prefixes">Optional prefixes for base scale names.</param>
        /// <param name="unitsPrefixes">Optional prefixes for unit multipliers.</param>
        /// <param name="tensPrefixes">Optional prefixes for ten multipliers.</param>
        /// <param name="hundredsPrefixes">Optional prefixes for hundred multipliers.</param>
        /// <param name="firstLetterUppercase">Whether the generated name should start with a capital letter.</param>
        public NumberScale(
                IReadOnlyList<string> staticValues,
                IReadOnlyList<string> scaleSuffixes,
                int startIndex = 0,
                string? voidGroup = null,
                string? groupSeparator = null,
                IReadOnlyList<string>? scale0Prefixes = null,
                IReadOnlyList<string>? unitsPrefixes = null,
                IReadOnlyList<string>? tensPrefixes = null,
                IReadOnlyList<string>? hundredsPrefixes = null,
                bool firstLetterUppercase = false)
        {
            StaticValues = staticValues.Arg().MustNotBeNull().Value.ToImmutableArray();
            for (int i = 0; i < StaticValues.Count; i++)
                if (StaticValues[i] is null)
                    throw new ArgumentException(
                        $"staticValues contains null at index {i}.", nameof(staticValues));

            ScaleSuffixes = scaleSuffixes.Arg().MustNotBeNull().Value.ToImmutableArray();
            for (int i = 0; i < ScaleSuffixes.Count; i++)
                if (ScaleSuffixes[i] is null)
                    throw new ArgumentException(
                        $"scaleSuffixes contains null at index {i}.", nameof(scaleSuffixes));

            if (startIndex < 0)
                throw new ArgumentOutOfRangeException(nameof(startIndex),
                    $"startIndex must be non-negative; got {startIndex}.");

            StartIndex = startIndex;
            FirstLetterUppercase = firstLetterUppercase;

            VoidGroup = string.IsNullOrEmpty(voidGroup)
                ? "ni"
                : voidGroup;
            // null (not set in XML) → default "lli"; explicit "" → no separator between prefix and suffix
            GroupSeparator = groupSeparator ?? "lli";

            Scale0Prefixes = scale0Prefixes?.ToImmutableArray();
            UnitsPrefixes = unitsPrefixes?.ToImmutableArray();
            TensPrefixes = tensPrefixes?.ToImmutableArray();
            HundredsPrefixes = hundredsPrefixes?.ToImmutableArray();

            // Prefix tables used for dynamic generation must each have exactly 10 entries
            // (one per decimal digit 0–9) so that index-by-digit lookups cannot fail.
            if (Scale0Prefixes != null) ValidatePrefixTable(Scale0Prefixes, nameof(scale0Prefixes));
            if (UnitsPrefixes != null) ValidatePrefixTable(UnitsPrefixes, nameof(unitsPrefixes));
            if (TensPrefixes != null) ValidatePrefixTable(TensPrefixes, nameof(tensPrefixes));
            if (HundredsPrefixes != null) ValidatePrefixTable(HundredsPrefixes, nameof(hundredsPrefixes));

            // Parse the composition tables once; name generation then works on the parsed components.
            parsedUnits = UnitsPrefixes == null ? null : ParsePrefixTable(UnitsPrefixes, nameof(unitsPrefixes));
            parsedTens = TensPrefixes == null ? null : ParsePrefixTable(TensPrefixes, nameof(tensPrefixes));
            parsedHundreds = HundredsPrefixes == null ? null : ParsePrefixTable(HundredsPrefixes, nameof(hundredsPrefixes));
        }

        /// <summary>Validates that a decimal digit-prefix table has exactly 10 entries (one per decimal digit 0–9) and contains no null entries.</summary>
        /// <param name="table">Table to validate.</param>
        /// <param name="paramName">Public constructor parameter represented by the table.</param>
        private static void ValidatePrefixTable(IReadOnlyList<string> table, string paramName)
        {
            if (table.Count != 10)
                throw new ArgumentException(
                    $"Prefix table '{paramName}' must have exactly 10 entries (one per decimal digit 0–9); got {table.Count}.",
                    paramName);
            for (int i = 0; i < table.Count; i++)
                if (table[i] is null)
                    throw new ArgumentException(
                        $"Prefix table '{paramName}' contains null at index {i}.", paramName);
        }

        /// <summary>
        /// Gets the static names associated with the first scale levels.
        /// </summary>
        public IReadOnlyList<string> StaticValues { get; }

        /// <summary>
        /// Gets the list of suffixes appended to generated scale names.
        /// </summary>
        public IReadOnlyList<string> ScaleSuffixes { get; }

        /// <summary>
        /// Gets the index offset applied when calculating dynamic scale names.
        /// </summary>
        public int StartIndex { get; }

        /// <summary>
        /// Gets a value indicating whether generated names should start with a capital letter.
        /// </summary>
        public bool FirstLetterUppercase { get; }

        private readonly string VoidGroup;
        private readonly string GroupSeparator;

        /// <summary>
        /// Gets the junction inserted between the last prefix group and the suffix, or <see langword="null"/> when the
        /// group separator is used there too (the default). A language whose loans join the suffix differently from the
        /// groups sets it: Wolof groupSeparator "li" with suffixSeparator "l" gives milyoŋ (mi + l + yoŋ) and, for 1000,
        /// milinilyoŋ (mi + li + ni + l + yoŋ). An empty string joins the suffix directly.
        /// </summary>
        public string? SuffixSeparator { get; init; }

        /// <summary>
        /// Gets the default junction between a group multiplier and its scale noun, or <see langword="null"/> when the
        /// language <see cref="NumberToStringConverter.Separator"/> is used there (the historical behaviour). An exact
        /// scale may override it (<see cref="NumberToStringConverter.ScaleFormMultiplierSeparators"/>); a generated scale
        /// always uses it. An empty string joins the multiplier and the noun directly; the value is never trimmed.
        /// Finnish sets a space, overridden by an empty string for the thousands: <c>kaksituhatta</c> but
        /// <c>kaksi miljoonaa</c>.
        /// </summary>
        public string? MultiplierSeparator { get; init; }

        /// <summary>Backing field of <see cref="PairedScalesFrom"/>.</summary>
        private readonly int? _pairedScalesFrom;

        /// <summary>
        /// Gets the first scale index from which the scales are paired, or <see langword="null"/> when every scale is
        /// named (the default). From that index on, only every other scale is named (<c>from</c>, <c>from + 2</c> …):
        /// the multiplier of a named scale spans its own group and the group above it, and is read as a complete
        /// cardinal, so the scale above a named one is the thousands of its multiplier and has no name of its own
        /// (<see cref="GetScaleName"/> rejects it). Finnish pairs from 4: 10^12 is <c>biljoona</c>, 10^15
        /// <c>tuhat biljoonaa</c> (no <c>biljardi</c>), 2 003 × 10^12 <c>kaksituhatta kolme biljoonaa</c>.
        /// The variants a generated form forces on that multiplier drive its whole rendering. A converter rejects a
        /// pairing whose two groups exceed 18 digits together (a group size above 9), since a multiplier is a
        /// <see cref="long"/>.
        /// </summary>
        /// <exception cref="ArgumentOutOfRangeException">The value is lower than 1.</exception>
        public int? PairedScalesFrom
        {
            get => _pairedScalesFrom;
            init
            {
                if (value is < 1)
                    throw new ArgumentOutOfRangeException(nameof(PairedScalesFrom), value,
                        "PairedScalesFrom must be at least 1 (the first scale whose multiplier spans two groups).");
                _pairedScalesFrom = value;
            }
        }

        /// <summary>
        /// Determines whether <paramref name="scale"/> is the upper scale of a pair (see <see cref="PairedScalesFrom"/>):
        /// its group belongs to the multiplier of the named scale below it.
        /// </summary>
        /// <param name="scale">The scale index.</param>
        /// <returns><see langword="true"/> when the scale has no name of its own.</returns>
        internal bool IsPairedUpperScale(int scale)
            => _pairedScalesFrom is int from && scale > from && ((scale - from) & 1) == 1;

        private static readonly Regex PrefixParser = PrefixParserRegex();

        /// <summary>Parsed <see cref="UnitsPrefixes"/>, or <see langword="null"/> when the table is not configured.</summary>
        private readonly PrefixComponent[]? parsedUnits;

        /// <summary>Parsed <see cref="TensPrefixes"/>, or <see langword="null"/> when the table is not configured.</summary>
        private readonly PrefixComponent[]? parsedTens;

        /// <summary>Parsed <see cref="HundredsPrefixes"/>, or <see langword="null"/> when the table is not configured.</summary>
        private readonly PrefixComponent[]? parsedHundreds;

        /// <summary>
        /// Gets the prefixes used for the base scale (10⁰) names, or <see langword="null"/> when
        /// not configured. Must be provided (directly or via <c>baseOn</c> inheritance) for
        /// languages that use dynamic scale generation beyond the static names. Every base-1000 group
        /// of the prefix value between 1 and 9 uses this table, including a group above the first one
        /// (Conway-Wechsler 1000 is "mi" + "ni"), so entries 1 to 9 must be non-empty for an unbounded scale.
        /// </summary>
        public IReadOnlyList<string>? Scale0Prefixes { get; }

        /// <summary>
        /// Gets the prefixes used when building unit multipliers, or <see langword="null"/> when
        /// not configured. Required only for scales whose prefix value exceeds 9.
        /// </summary>
        /// <remarks>
        /// The units, tens and hundreds entries compose a base-1000 group between 10 and 999, read in that order.
        /// Each entry follows <c>(start)stem[default|-illi=&gt;form](end)</c>, every part but the stem being optional:
        /// <c>end</c> lists the linking consonants the component may take before the next one, the first one accepted
        /// by the next component's <c>start</c> markers being inserted (each letter is a marker, unless the list is
        /// comma-separated: <c>се(кс,с)</c> takes the two-letter кс or с); the bracketed ending uses <c>form</c> when the
        /// component is the last of its group, right before the -illi- junction, and <c>default</c> otherwise
        /// (<c>(ns)trigint[a|-illi=&gt;i]</c>: trigintillion, trigintacentillion).
        /// </remarks>
        public IReadOnlyList<string>? UnitsPrefixes { get; }

        /// <summary>
        /// Gets the prefixes used when building tens multipliers, or <see langword="null"/> when
        /// not configured. Required only for scales whose prefix value exceeds 9.
        /// </summary>
        public IReadOnlyList<string>? TensPrefixes { get; }

        /// <summary>
        /// Gets the prefixes used when building hundreds multipliers, or <see langword="null"/> when
        /// not configured. Required only for scales whose prefix value exceeds 9.
        /// </summary>
        public IReadOnlyList<string>? HundredsPrefixes { get; }

        /// <summary>
        /// Gets whether every non-negative value can be named: every group index can, except the upper scales of the
        /// pairs (see <see cref="PairedScalesFrom"/>), which are read inside the multiplier of the scale below.
        /// </summary>
        public bool IsUnbounded => ScaleSuffixes.Count > 0
            && ScaleSuffixes.All(suffix => !string.IsNullOrWhiteSpace(suffix))
            && Scale0Prefixes != null
            && UnitsPrefixes != null
            && TensPrefixes != null
            && HundredsPrefixes != null
            && Scale0Prefixes.Skip(1).All(prefix => prefix.Length > 0)
            && HasEveryDigit(parsedUnits!)
            && HasEveryDigit(parsedTens!)
            && HasEveryDigit(parsedHundreds!);

        /// <summary>Determines whether entries 1 to 9 of a parsed composition table are all non-empty.</summary>
        /// <param name="table">Parsed units, tens or hundreds table.</param>
        /// <returns><see langword="true"/> when every non-zero digit contributes a component.</returns>
        private static bool HasEveryDigit(PrefixComponent[] table)
        {
            for (int digit = 1; digit < table.Length; digit++)
                if (table[digit].IsEmpty) return false;
            return true;
        }

        /// <summary>Determines whether the scale can safely name the supplied group index.</summary>
        /// <param name="groupIndex">The zero-based large-number group index.</param>
        /// <returns><see langword="true"/> when naming is guaranteed.</returns>
        public bool CanNameGroup(int groupIndex)
        {
            if (groupIndex < 0) return false;
            try
            {
                string name = GetScaleName(groupIndex);
                return groupIndex == 0 || !string.IsNullOrWhiteSpace(name);
            }
            catch (InvalidOperationException)
            {
                return false;
            }
            catch (IndexOutOfRangeException)
            {
                return false;
            }
        }


        /// <summary>
        /// Retrieves the name of the scale for a given power of 10.
        /// </summary>
        /// <exception cref="InvalidOperationException">
        /// The scale cannot be named: it exceeds the static names and no suffix is configured, or it is the upper scale
        /// of a pair (see <see cref="PairedScalesFrom"/>).
        /// </exception>
        public string GetScaleName(int scale)
        {
            if (IsPairedUpperScale(scale))
                throw new InvalidOperationException(
                    $"scale {scale} has no name of its own: the scales are paired from {PairedScalesFrom}, so its group is " +
                    $"the upper half of the multiplier of scale {scale - 1}.");
            if (TryGetDynamicScaleInfo(scale, out long prefix, out int suffixIndex))
                return BuildDynamicName(prefix, ScaleSuffixes[suffixIndex]);
            if (scale < StaticValues.Count) return StaticValues[scale];
            throw new InvalidOperationException(
                $"scale {scale} exceeds the {StaticValues.Count} static names and no scaleSuffixes are configured " +
                "for dynamic generation. Either add more static names or provide at least one suffix.");
        }

        /// <summary>
        /// Gets the generation metadata of a dynamically named scale: its prefix value (the value handed to
        /// <see cref="BuildDynamicName"/>, 1 for the first generated scale) and the index of its suffix in
        /// <see cref="ScaleSuffixes"/>. This is the single place where a scale index is mapped to its prefix
        /// and suffix; <see cref="GetScaleName"/> and the generated scale forms of the converter both use it.
        /// </summary>
        /// <param name="scale">The scale index (0 = units).</param>
        /// <param name="prefix">The prefix value of a generated scale, 0 otherwise.</param>
        /// <param name="suffixIndex">The suffix index of a generated scale, -1 otherwise.</param>
        /// <returns>
        /// <see langword="true"/> for a generated scale; <see langword="false"/> for a static scale or when
        /// no suffix is configured.
        /// </returns>
        /// <exception cref="ArgumentOutOfRangeException"><paramref name="scale"/> is negative.</exception>
        internal bool TryGetDynamicScaleInfo(int scale, out long prefix, out int suffixIndex)
        {
            if (scale < 0)
                throw new ArgumentOutOfRangeException(nameof(scale),
                    $"scale must be non-negative; got {scale}.");
            if (scale < StaticValues.Count || ScaleSuffixes.Count == 0)
            {
                prefix = 0;
                suffixIndex = -1;
                return false;
            }

            long dynamicScale = (long)scale - StaticValues.Count + StartIndex;
            var (quotient, remainder) = long.DivRem(dynamicScale, ScaleSuffixes.Count);
            prefix = quotient + 1;
            suffixIndex = (int)remainder;
            return true;
        }

        /// <summary>
        /// Builds a dynamic scale name from its prefix value (the Conway-Wechsler index for the Latin tables) and its suffix.
        /// The value is split into base-1000 groups, most significant first; every group is named on its own by
        /// <see cref="AppendPrefixGroup"/>; the groups are joined by the group separator, and the last one is followed by
        /// <see cref="SuffixSeparator"/> (the group separator when not set), then by the suffix.
        /// </summary>
        /// <param name="prefix">Positive prefix value; 1 names the first dynamic scale (e.g. million).</param>
        /// <param name="suffix">Suffix appended after the last group separator (e.g. "on" or "ard").</param>
        /// <returns>The generated name, capitalized once when <see cref="FirstLetterUppercase"/> is set.</returns>
        internal string BuildDynamicName(long prefix, string suffix)
        {
            if (prefix < 1)
                throw new ArgumentOutOfRangeException(nameof(prefix), $"prefix must be positive; got {prefix}.");

            // A long has at most 19 decimal digits, hence at most 7 groups of three digits.
            Span<int> groups = stackalloc int[7];
            int count = 0;
            for (long remaining = prefix; remaining > 0; count++)
            {
                (remaining, long group) = long.DivRem(remaining, 1000);
                groups[count] = (int)group;
            }

            var value = new StringBuilder();
            for (int i = count - 1; i >= 0; i--)
            {
                AppendPrefixGroup(value, groups[i], prefix);
                value.Append(i > 0 ? GroupSeparator : SuffixSeparator ?? GroupSeparator);
            }
            value.Append(suffix);

            if (FirstLetterUppercase && value.Length > 0)
                value[0] = char.ToUpperInvariant(value[0]);
            return value.ToString();
        }

        /// <summary>
        /// Appends the name of one base-1000 group. Every group, the first one included, is named as an independent
        /// index: 0 is the void-group placeholder, 1..9 is <see cref="Scale0Prefixes"/>, and 10..999 is composed from
        /// the units, tens and hundreds tables, read in that order.
        /// </summary>
        /// <param name="builder">Builder receiving the group name.</param>
        /// <param name="group">Group value, between 0 and 999.</param>
        /// <param name="prefix">Complete prefix value, used in error messages.</param>
        private void AppendPrefixGroup(StringBuilder builder, int group, long prefix)
        {
            if (group == 0)
            {
                builder.Append(VoidGroup);
                return;
            }

            if (group < 10)
            {
                if (Scale0Prefixes == null)
                    throw new InvalidOperationException(
                        $"Scale0Prefixes is not configured for prefix value {prefix}. " +
                        "Provide it directly in the NumberScale element or inherit it via baseOn.");
                string name = Scale0Prefixes[group];
                if (name.Length == 0)
                    throw new InvalidOperationException(
                        $"Scale0Prefixes[{group}] is empty, so prefix value {prefix} cannot be named.");
                builder.Append(name);
                return;
            }

            if (parsedUnits == null || parsedTens == null || parsedHundreds == null)
                throw new InvalidOperationException(
                    $"HundredsPrefixes, TensPrefixes, and UnitsPrefixes must all be configured for prefix value {prefix} " +
                    "(a group exceeds 9). Provide them directly or inherit via baseOn.");

            (int hundreds, int rest) = Math.DivRem(group, 100);
            (int tens, int units) = Math.DivRem(rest, 10);
            ReadOnlySpan<PrefixComponent> components = [parsedUnits[units], parsedTens[tens], parsedHundreds[hundreds]];
            ReadOnlySpan<int> digits = [units, tens, hundreds];
            for (int i = 0; i < components.Length; i++)
                if (digits[i] != 0 && components[i].IsEmpty)
                    throw new InvalidOperationException(
                        $"The {ComponentTableNames[i]} entry for digit {digits[i]} is empty, so prefix value {prefix} cannot be named.");

            for (int i = 0; i < components.Length; i++)
            {
                var component = components[i];
                if (component.IsEmpty) continue;

                int next = i + 1;
                while (next < components.Length && components[next].IsEmpty) next++;
                if (next == components.Length)
                {
                    // Last component of the group: it is followed by the -illi- junction.
                    builder.Append(component.IlliValue);
                    break;
                }

                builder.Append(component.Value);
                // At most one linking consonant: the first end marker that the next component accepts.
                foreach (string marker in component.End)
                {
                    if (Array.IndexOf(components[next].Start, marker) >= 0)
                    {
                        builder.Append(marker);
                        break;
                    }
                }
            }
        }

        /// <summary>
        /// Parses a units, tens or hundreds table. Each entry follows <c>(start)stem[default|-illi=&gt;form](end)</c>,
        /// every part except the stem being optional: <c>start</c> lists the markers accepted from the preceding
        /// component, <c>end</c> the linking consonants this component may take before the next one (the first accepted
        /// one is inserted), and the bracketed ending selects <c>form</c> when the component is the last of its group
        /// (before the -illi- junction) and <c>default</c> otherwise. A marker list separated by commas holds
        /// multi-letter linking consonants (<c>се(кс,с)</c>). An empty entry is an empty component; any other
        /// entry must match the grammar completely, or <see cref="ArgumentException"/> is thrown.
        /// </summary>
        /// <param name="table">Validated ten-entry table.</param>
        /// <param name="paramName">Public constructor parameter represented by the table.</param>
        /// <returns>The parsed components, indexed by digit.</returns>
        private static PrefixComponent[] ParsePrefixTable(IReadOnlyList<string> table, string paramName)
        {
            var result = new PrefixComponent[table.Count];
            for (int digit = 0; digit < table.Count; digit++)
            {
                if (table[digit].Length == 0)
                {
                    result[digit] = PrefixComponent.Empty;
                    continue;
                }

                Match match = PrefixParser.Match(table[digit]);
                if (!match.Success)
                    throw new ArgumentException(
                        $"Prefix entry '{table[digit]}' (digit {digit}) does not follow the (start)stem[default|-illi=>form](end) grammar.",
                        paramName);

                string stem = match.Groups["value"].Value;
                string value = stem, illiValue = stem;
                if (match.Groups["endings"].Success)
                {
                    (string defaultEnding, string illiEnding) = ParseEndings(match.Groups["endings"].Value, table[digit], paramName);
                    value = stem + defaultEnding;
                    illiValue = stem + illiEnding;
                }
                result[digit] = new PrefixComponent(
                    ParseMarkers(match.Groups["start"].Value), value, ParseMarkers(match.Groups["end"].Value), illiValue);
            }
            return result;
        }

        /// <summary>
        /// Splits a <c>(start)</c> or <c>(end)</c> marker list into linking markers. Without a comma every character is
        /// one marker (<c>nxs</c>: n, x, s); with commas every comma-separated token is one marker, so a linking consonant
        /// may be spelled with several letters (<c>кс,с</c>: кс, с). The prefix grammar already rejects empty tokens.
        /// </summary>
        /// <param name="markers">Marker list captured between the parentheses, or an empty string when absent.</param>
        /// <returns>The markers in priority order; empty when the list is absent.</returns>
        private static string[] ParseMarkers(string markers)
        {
            if (markers.Length == 0) return [];
            if (markers.Contains(',')) return markers.Split(',');
            var result = new string[markers.Length];
            for (int i = 0; i < markers.Length; i++)
                result[i] = markers[i].ToString();
            return result;
        }

        /// <summary>Parses the bracketed ending list <c>default|-illi=&gt;form</c> of a prefix table entry.</summary>
        /// <param name="endings">Text between the brackets.</param>
        /// <param name="entry">Complete table entry, used in error messages.</param>
        /// <param name="paramName">Public constructor parameter represented by the table.</param>
        /// <returns>The default ending and the ending used before the -illi- junction (the default when absent).</returns>
        private static (string Default, string Illi) ParseEndings(string endings, string entry, string paramName)
        {
            string[] parts = endings.Split('|');
            string defaultEnding = parts[0];
            if (defaultEnding.Contains("=>", StringComparison.Ordinal))
                throw new ArgumentException(
                    $"Prefix entry '{entry}' must start its ending list with the default ending, not a context.", paramName);

            string? illiEnding = null;
            for (int i = 1; i < parts.Length; i++)
            {
                int arrow = parts[i].IndexOf("=>", StringComparison.Ordinal);
                if (arrow < 0)
                    throw new ArgumentException(
                        $"Prefix entry '{entry}' has the alternative ending '{parts[i]}' without a 'context=>ending' form.", paramName);
                string context = parts[i][..arrow];
                if (context != IlliContext)
                    throw new ArgumentException(
                        $"Prefix entry '{entry}' uses the unsupported ending context '{context}'; only '{IlliContext}' is supported.", paramName);
                if (illiEnding != null)
                    throw new ArgumentException(
                        $"Prefix entry '{entry}' declares the '{IlliContext}' context more than once.", paramName);
                illiEnding = parts[i][(arrow + 2)..];
            }
            return (defaultEnding, illiEnding ?? defaultEnding);
        }

        /// <summary>Names of the composition tables, in the units, tens, hundreds order of a group.</summary>
        private static readonly string[] ComponentTableNames = [nameof(UnitsPrefixes), nameof(TensPrefixes), nameof(HundredsPrefixes)];

        /// <summary>Ending context naming the position before the -illi- junction, whatever the group separator spells.</summary>
        private const string IlliContext = "-illi";

        /// <summary>One parsed entry of a units, tens or hundreds prefix table.</summary>
        /// <param name="Start">Markers accepted from the preceding component's end markers.</param>
        /// <param name="Value">Text used when another component of the group follows.</param>
        /// <param name="End">Linking consonants this component may take, in priority order; each one is inserted verbatim.</param>
        /// <param name="IlliValue">Text used when the component is the last of its group.</param>
        private readonly record struct PrefixComponent(string[] Start, string Value, string[] End, string IlliValue)
        {
            /// <summary>Gets the component standing for an empty table entry.</summary>
            public static PrefixComponent Empty { get; } = new([], "", [], "");

            /// <summary>Gets whether the component contributes nothing to the name.</summary>
            public bool IsEmpty => Value.Length == 0 && IlliValue.Length == 0;
        }

        /// <summary>
        /// Matches a complete prefix table entry: <c>(start)stem[endings](end)</c>, nothing before or after. A marker list
        /// is either a run of single-letter markers or comma-separated non-empty tokens (no leading, trailing or doubled comma).
        /// </summary>
        [GeneratedRegex(@"\A(\((?<start>\w+(,\w+)*)\))?(?<value>\w+)(\[(?<endings>[^\]]*)\])?(\((?<end>\w+(,\w+)*)\))?\z", RegexOptions.Compiled)]
        private static partial Regex PrefixParserRegex();
    }
}
