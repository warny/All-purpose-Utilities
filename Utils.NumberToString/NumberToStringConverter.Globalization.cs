using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Globalization;
using System.Numerics;
using System.Reflection;
using System.Runtime.ExceptionServices;
using System.Xml;
using System.Xml.Linq;
using System.Xml.Schema;
using System.Xml.Serialization;
using Utils.Collections;
using Utils.Range;

namespace Utils.NumberToString
{
    public partial class NumberToStringConverter
    {
        /// <summary>Controls whether an XML configuration is validated against the embedded schema.</summary>
        internal enum ConfigurationSchemaValidation
        {
            /// <summary>Skips schema validation while retaining secure XML parsing and semantic validation.</summary>
            Skip,

            /// <summary>Validates the document against the embedded configuration schema.</summary>
            Validate
        }

        /// <summary>
        /// Gets the ordered configuration documents distributed with the package. Scale bases must
        /// precede languages that inherit from them.
        /// </summary>
        internal static IReadOnlyList<BuiltInConfigurationSource> BuiltInConfigurations { get; } =
        [
            new("SCALE", () => NumberConverterResources.NumberConvertionConfiguration_SCALE),
            new("FR-fr-ca", () => NumberConverterResources.NumberConvertionConfiguration_FR_fr_ca),
            new("FR-be", () => NumberConverterResources.NumberConvertionConfiguration_FR_be),
            new("FR-ch", () => NumberConverterResources.NumberConvertionConfiguration_FR_ch),
            new("DE", () => NumberConverterResources.NumberConvertionConfiguration_DE),
            new("DE-ch", () => NumberConverterResources.NumberConvertionConfiguration_DE_ch),
            new("DA", () => NumberConverterResources.NumberConvertionConfiguration_DA),
            new("EN", () => NumberConverterResources.NumberConvertionConfiguration_EN),
            new("EN-GB", () => NumberConverterResources.NumberConvertionConfiguration_EN_GB),
            new("ES", () => NumberConverterResources.NumberConvertionConfiguration_ES),
            new("BG", () => NumberConverterResources.NumberConvertionConfiguration_BG),
            new("CA", () => NumberConverterResources.NumberConvertionConfiguration_CA),
            new("CA-valencia", () => NumberConverterResources.NumberConvertionConfiguration_CA_valencia),
            new("EU", () => NumberConverterResources.NumberConvertionConfiguration_EU),
            new("FA", () => NumberConverterResources.NumberConvertionConfiguration_FA),
            new("GL", () => NumberConverterResources.NumberConvertionConfiguration_GL),
            new("IT", () => NumberConverterResources.NumberConvertionConfiguration_IT),
            new("CS", () => NumberConverterResources.NumberConvertionConfiguration_CS),
            new("SK", () => NumberConverterResources.NumberConvertionConfiguration_SK),
            new("FI", () => NumberConverterResources.NumberConvertionConfiguration_FI),
            new("AR", () => NumberConverterResources.NumberConvertionConfiguration_AR),
            new("HE", () => NumberConverterResources.NumberConvertionConfiguration_HE),
            new("HR", () => NumberConverterResources.NumberConvertionConfiguration_HR),
            new("HU", () => NumberConverterResources.NumberConvertionConfiguration_HU),
            new("ZH", () => NumberConverterResources.NumberConvertionConfiguration_ZH),
            new("KO", () => NumberConverterResources.NumberConvertionConfiguration_KO),
            new("JA", () => NumberConverterResources.NumberConvertionConfiguration_JA),
            new("PT", () => NumberConverterResources.NumberConvertionConfiguration_PT),
            new("PL", () => NumberConverterResources.NumberConvertionConfiguration_PL),
            new("HI", () => NumberConverterResources.NumberConvertionConfiguration_HI),
            new("ID", () => NumberConverterResources.NumberConvertionConfiguration_ID),
            new("MS", () => NumberConverterResources.NumberConvertionConfiguration_MS),
            new("EL", () => NumberConverterResources.NumberConvertionConfiguration_EL),
            new("NL", () => NumberConverterResources.NumberConvertionConfiguration_NL),
            new("NO", () => NumberConverterResources.NumberConvertionConfiguration_NO),
            new("RO", () => NumberConverterResources.NumberConvertionConfiguration_RO),
            new("RU", () => NumberConverterResources.NumberConvertionConfiguration_RU),
            new("SV", () => NumberConverterResources.NumberConvertionConfiguration_SV),
            new("SW", () => NumberConverterResources.NumberConvertionConfiguration_SW),
            new("TR", () => NumberConverterResources.NumberConvertionConfiguration_TR),
            new("UK", () => NumberConverterResources.NumberConvertionConfiguration_UK),
            new("VN", () => NumberConverterResources.NumberConvertionConfiguration_VN),
            new("ZU", () => NumberConverterResources.NumberConvertionConfiguration_ZU),
            new("EE", () => NumberConverterResources.NumberConvertionConfiguration_EE),
            new("WO", () => NumberConverterResources.NumberConvertionConfiguration_WO)
        ];

        /// <summary>Identifies one ordered built-in XML configuration document.</summary>
        /// <param name="Name">The diagnostic resource name.</param>
        /// <param name="ConfigurationFactory">Retrieves the XML configuration content.</param>
        internal sealed record BuiltInConfigurationSource(string Name, Func<string> ConfigurationFactory);

        /// <summary>Describes a built-in document that could not be initialized.</summary>
        /// <param name="Name">The diagnostic resource name.</param>
        /// <param name="Exception">The original initialization exception.</param>
        internal sealed record BuiltInConfigurationFailure(string Name, Exception Exception);

        /// <summary>Contains the successful converters and retained failures from built-in initialization.</summary>
        internal sealed class BuiltInInitializationResult
        {
            /// <summary>Initializes a result from isolated initialization state.</summary>
            /// <param name="converters">Converters published by successful documents.</param>
            /// <param name="failures">Failures recorded in source order.</param>
            internal BuiltInInitializationResult(
                IReadOnlyDictionary<string, NumberToStringConverter> converters,
                IReadOnlyList<BuiltInConfigurationFailure> failures)
            {
                Converters = converters;
                Failures = failures;
            }

            /// <summary>Gets converters built by successful documents.</summary>
            internal IReadOnlyDictionary<string, NumberToStringConverter> Converters { get; }

            /// <summary>Gets failures in built-in source order.</summary>
            internal IReadOnlyList<BuiltInConfigurationFailure> Failures { get; }
        }

        private static readonly XmlSerializer ConfigurationSerializer =
            new(typeof(NumbersXmlModel), "Utils/NumberConvertionConfiguration.xsd");

        private static readonly Lazy<XmlSchemaSet> ConfigurationSchemas = new(CreateConfigurationSchemas);

        static NumberToStringConverter()
        {
            BuiltInInitialization = InitializeBuiltInConfigurations(BuiltInConfigurations, publishToGlobalRegistry: true);
        }

        /// <summary>Gets the diagnostic result of the package's eager built-in initialization.</summary>
        internal static BuiltInInitializationResult BuiltInInitialization { get; }

        // Caches configurations for different cultures — ConcurrentDictionary for thread-safety
        private static readonly ConcurrentDictionary<string, NumberToStringConverter> CachedConfigurations = new(StringComparer.InvariantCultureIgnoreCase);

        // Explicitly registered language-specifics instances, consulted before reflection
        private static readonly ConcurrentDictionary<string, Func<INumberToStringLanguageSpecifics>> _registeredSpecifics = new(StringComparer.Ordinal);

        // Single resolution registry for lexical-form-selector activators, backed by the
        // repository-standard Utils.Collections.CachedLoader rather than a bespoke cache.
        // Explicit registrations (RegisterLexicalFormSelector) and the built-in "default" alias
        // are written directly into the cache, so both take precedence over — and never invoke —
        // the reflection-based loader below; any other key is resolved by that loader on first use
        // and reused afterwards. The cached value is always an ACTIVATION STRATEGY
        // (Func&lt;LexicalFormSelectorConfiguration, ILexicalFormSelector&gt;), never a configured
        // instance, so the same type name can be re-invoked with a different configuration per
        // unit without re-discovering its type/constructor.
        //
        // Concurrency: the backing store is a ConcurrentDictionary, but CachedLoader's
        // check-then-load-then-store sequence over it is not atomic (see CachedLoader.CreateGetValue).
        // Under a race, the reflection loader may therefore run more than once for the same
        // not-yet-cached type name; each run is deterministic and side-effect-free, so this is
        // benign — only one of the resulting activators ends up cached, and every resolution still
        // returns a correctly-configured selector. This is CachedLoader's real guarantee: not a
        // strict single-execution lock, but a converging, eventually-single cache entry per key.
        private static readonly CachedLoader<string, Func<LexicalFormSelectorConfiguration, ILexicalFormSelector>> _lexicalFormSelectorActivators =
            CreateLexicalFormSelectorActivatorCache();

        private static CachedLoader<string, Func<LexicalFormSelectorConfiguration, ILexicalFormSelector>> CreateLexicalFormSelectorActivatorCache()
        {
            var cache = new CachedLoader<string, Func<LexicalFormSelectorConfiguration, ILexicalFormSelector>>(
                LoadLexicalFormSelectorActivator,
                new ConcurrentDictionary<string, Func<LexicalFormSelectorConfiguration, ILexicalFormSelector>>(StringComparer.Ordinal));
            // The built-in alias flows through the same preload mechanism a future built-in (e.g. a
            // CLDR or modulo-range selector) would use — ResolveLexicalFormSelector has no
            // special-cased "typeName == default" branch.
            cache["default"] = _ => DefaultLexicalFormSelector.Instance;
            return cache;
        }

        private static readonly object ConfigurationLock = new();

        // Stores resolved language definitions for cross-document baseOn resolution.
        // A LanguageDefinition (not the public LanguageType) is cached so that a child in a later
        // document still sees which fields the base declared explicitly versus inherited.
        private static readonly ConcurrentDictionary<string, LanguageDefinition> _cachedLanguageTypes = new(StringComparer.OrdinalIgnoreCase);

        // Stores definitions produced by successful ReadConfiguration calls. This compatibility
        // cache supports later reads without exposing those definitions to registration paths.
        private static readonly ConcurrentDictionary<string, LanguageDefinition> _readConfigurationDefinitions = new(StringComparer.OrdinalIgnoreCase);

        /// <summary>
        /// Initializes built-in documents sequentially and atomically per document. Successful
        /// documents become bases for later <c>baseOn</c> references, while ordinary configuration
        /// failures are retained and do not prevent independent later documents from loading.
        /// Public registration remains a separate, fully atomic batch operation.
        /// </summary>
        /// <param name="configurations">The named documents in dependency order.</param>
        /// <param name="publishToGlobalRegistry">Whether successful documents are published to the process-wide registry.</param>
        /// <returns>The successful local registry and failures in source order.</returns>
        internal static BuiltInInitializationResult InitializeBuiltInConfigurations(
            IReadOnlyList<BuiltInConfigurationSource> configurations,
            bool publishToGlobalRegistry = false)
        {
            ArgumentNullException.ThrowIfNull(configurations);
            var converters = new Dictionary<string, NumberToStringConverter>(StringComparer.OrdinalIgnoreCase);
            var definitions = new Dictionary<string, LanguageDefinition>(StringComparer.OrdinalIgnoreCase);
            var failures = new List<BuiltInConfigurationFailure>();

            foreach (BuiltInConfigurationSource source in configurations)
            {
                try
                {
                    string configuration = source.ConfigurationFactory();
                    ConfigurationBatch batch = BuildConfiguration(
                        configuration,
                        definitions,
                        ConfigurationSchemaValidation.Skip,
                        definitions);
                    string[] collisions = batch.Converters.Keys.Where(converters.ContainsKey).ToArray();
                    if (collisions.Length > 0)
                        throw new InvalidOperationException($"Cultures already registered: {string.Join(", ", collisions)}.");

                    foreach (var (culture, converter) in batch.Converters)
                    {
                        converters.Add(culture, converter);
                        definitions.Add(culture, batch.Definitions[culture]);
                    }
                }
                catch (Exception exception) when (!IsFatalInitializationException(exception))
                {
                    failures.Add(new BuiltInConfigurationFailure(source.Name, exception));
                }
            }

            if (publishToGlobalRegistry)
            {
                foreach (var (culture, converter) in converters)
                {
                    CachedConfigurations[culture] = converter;
                    _cachedLanguageTypes[culture] = definitions[culture];
                }
            }

            return new BuiltInInitializationResult(converters, failures);
        }

        /// <summary>Determines whether an exception represents a catastrophic runtime failure.</summary>
        /// <param name="exception">The exception to classify.</param>
        /// <returns><see langword="true"/> when the exception must escape static initialization.</returns>
        private static bool IsFatalInitializationException(Exception exception) =>
            exception is OutOfMemoryException or StackOverflowException or AccessViolationException;

        /// <summary>
        /// Registers an <see cref="INumberToStringLanguageSpecifics"/> instance under a given type name
        /// so that XML configurations referencing that name find it without reflection.
        /// </summary>
        /// <remarks>
        /// <para>
        /// If an instance is already registered under <paramref name="typeName"/>, it is
        /// replaced silently. The registered instance is shared across all converters that
        /// reference the type name and is invoked concurrently during conversion.
        /// Implementations must therefore be stateless or internally thread-safe.
        /// </para>
        /// </remarks>
        /// <param name="typeName">
        /// The type name as it appears in <c>&lt;LanguageSpecifics&gt;</c> elements (full or short name).
        /// Must be non-null and non-whitespace.
        /// </param>
        /// <param name="instance">The instance to register. Must not be <see langword="null"/>.</param>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="instance"/> is <see langword="null"/>.</exception>
        /// <exception cref="ArgumentException">Thrown when <paramref name="typeName"/> is null, empty, or whitespace.</exception>
        public static void RegisterLanguageSpecifics(string typeName, INumberToStringLanguageSpecifics instance)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(typeName, nameof(typeName));
            ArgumentNullException.ThrowIfNull(instance);
            _registeredSpecifics[typeName] = () => instance;
        }

        /// <summary>Registers a factory that creates a language-specific implementation for each converter.</summary>
        /// <param name="typeName">The configured type name.</param>
        /// <param name="factory">The non-null factory.</param>
        public static void RegisterLanguageSpecifics(
            string typeName,
            Func<INumberToStringLanguageSpecifics> factory)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(typeName, nameof(typeName));
            ArgumentNullException.ThrowIfNull(factory);
            _registeredSpecifics[typeName] = factory;
        }

        /// <summary>
        /// Registers an <see cref="ILexicalFormSelector"/> instance under a given type name so
        /// that XML configurations referencing that name (via <c>formSelector="..."</c> or
        /// <c>&lt;LexicalFormSelector type="..."&gt;</c>) find it without reflection.
        /// </summary>
        /// <remarks>
        /// Writes directly into the shared activator cache (see
        /// <see cref="_lexicalFormSelectorActivators"/>), so this registration takes precedence
        /// over — and is never followed by — reflection-based resolution for the same type name.
        /// If a selector is already registered under <paramref name="typeName"/>, it is replaced
        /// silently. The registered instance is shared across every unit/converter that
        /// references the type name and may be invoked concurrently during conversion.
        /// Implementations must therefore be stateless or internally thread-safe.
        /// </remarks>
        /// <param name="typeName">The type name as it appears in <c>formSelector</c> attributes (full or short name).</param>
        /// <param name="instance">The instance to register. Must not be <see langword="null"/>.</param>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="instance"/> is <see langword="null"/>.</exception>
        /// <exception cref="ArgumentException">Thrown when <paramref name="typeName"/> is null, empty, or whitespace.</exception>
        public static void RegisterLexicalFormSelector(string typeName, ILexicalFormSelector instance)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(typeName, nameof(typeName));
            ArgumentNullException.ThrowIfNull(instance);
            _lexicalFormSelectorActivators[typeName] = _ => instance;
        }

        /// <summary>Registers a factory that creates a lexical-form-selector implementation for each converter, taking precedence over reflection.</summary>
        /// <param name="typeName">The configured type name.</param>
        /// <param name="factory">The non-null factory. Invoked once per resolution and ignores any selector-specific configuration.</param>
        public static void RegisterLexicalFormSelector(string typeName, Func<ILexicalFormSelector> factory)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(typeName, nameof(typeName));
            ArgumentNullException.ThrowIfNull(factory);
            _lexicalFormSelectorActivators[typeName] = _ => factory();
        }

        /// <summary>
        /// Registers a configuration-aware factory that creates a lexical-form-selector
        /// implementation for each converter, receiving the same <see cref="LexicalFormSelectorConfiguration"/>
        /// (including any selector-owned <c>&lt;Configuration&gt;</c> subtree) a reflection-resolved
        /// selector would receive. Use this overload when a registered name must still honor
        /// per-unit selector configuration (e.g. the same registered name used with different
        /// <c>&lt;Configuration&gt;</c> content on different units), taking precedence over reflection.
        /// </summary>
        /// <param name="typeName">The configured type name.</param>
        /// <param name="configuredFactory">The non-null, configuration-aware factory.</param>
        public static void RegisterLexicalFormSelector(string typeName, Func<LexicalFormSelectorConfiguration, ILexicalFormSelector> configuredFactory)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(typeName, nameof(typeName));
            ArgumentNullException.ThrowIfNull(configuredFactory);
            _lexicalFormSelectorActivators[typeName] = configuredFactory;
        }

        /// <summary>
        /// Loads number-to-string configurations embedded as XML strings.
        /// Duplicate normalized culture keys are rejected.
        /// </summary>
        /// <param name="configs">The XML documents describing language configurations.</param>
        public static void InitializeConfigurations(params string[] configs)
            => RegisterConfigurations((IEnumerable<string>)configs);

        /// <summary>
        /// Registers the provided language configurations for later lookup.
        /// Duplicate normalized culture keys are rejected by default.
        /// </summary>
        /// <param name="configs">The XML configuration documents to load.</param>
        public static void RegisterConfigurations(IEnumerable<string> configs)
            => RegisterConfigurations(configs, DuplicateCulturePolicy.Reject);

        /// <summary>
        /// Atomically registers configuration documents using an explicit collision policy.
        /// <see cref="DuplicateCulturePolicy.Reject"/> rejects the whole batch on a collision,
        /// <see cref="DuplicateCulturePolicy.KeepExisting"/> keeps both the existing converter and
        /// its definition authoritative, and <see cref="DuplicateCulturePolicy.Replace"/> publishes
        /// the candidate converter and definition.
        /// </summary>
        /// <param name="configs">The XML documents to register.</param>
        /// <param name="duplicateCulturePolicy">The collision policy.</param>
        public static void RegisterConfigurations(IEnumerable<string> configs, DuplicateCulturePolicy duplicateCulturePolicy)
            => RegisterConfigurations(configs, duplicateCulturePolicy, ConfigurationSchemaValidation.Validate);

        /// <summary>Atomically registers configuration documents using the specified schema policy.</summary>
        private static void RegisterConfigurations(IEnumerable<string> configs, DuplicateCulturePolicy duplicateCulturePolicy, ConfigurationSchemaValidation schemaValidation)
        {
            ArgumentNullException.ThrowIfNull(configs);
            if (!Enum.IsDefined(duplicateCulturePolicy))
                throw new ArgumentOutOfRangeException(
                    nameof(duplicateCulturePolicy),
                    duplicateCulturePolicy,
                    "Unsupported duplicate culture policy.");
            lock (ConfigurationLock)
            {
                var converters = new Dictionary<string, NumberToStringConverter>(StringComparer.OrdinalIgnoreCase);
                var definitions = new Dictionary<string, LanguageDefinition>(StringComparer.OrdinalIgnoreCase);
                Dictionary<string, LanguageDefinition>? authoritativeBaseDefinitions = null;
                if (duplicateCulturePolicy == DuplicateCulturePolicy.KeepExisting)
                {
                    authoritativeBaseDefinitions = new Dictionary<string, LanguageDefinition>(StringComparer.OrdinalIgnoreCase);
                    foreach (string culture in CachedConfigurations.Keys)
                        if (_cachedLanguageTypes.TryGetValue(culture, out LanguageDefinition? definition))
                            authoritativeBaseDefinitions.Add(culture, definition);
                }
                foreach (var configuration in configs)
                {
                    var batch = BuildConfiguration(
                        configuration,
                        definitions,
                        schemaValidation,
                        authoritativeBaseDefinitions: authoritativeBaseDefinitions);
                    foreach (var language in batch.Converters)
                    {
                        if (converters.TryAdd(language.Key, language.Value))
                        {
                            LanguageDefinition definition = batch.Definitions[language.Key];
                            definitions.Add(language.Key, definition);
                            authoritativeBaseDefinitions?.TryAdd(language.Key, definition);
                            continue;
                        }
                        if (duplicateCulturePolicy == DuplicateCulturePolicy.Reject)
                            throw new InvalidOperationException($"Duplicate normalized culture '{language.Key}' in configuration batch.");
                        if (duplicateCulturePolicy == DuplicateCulturePolicy.Replace)
                        {
                            converters[language.Key] = language.Value;
                            definitions[language.Key] = batch.Definitions[language.Key];
                        }
                    }
                }

                var collisions = converters.Keys.Where(CachedConfigurations.ContainsKey).ToArray();
                if (duplicateCulturePolicy == DuplicateCulturePolicy.Reject && collisions.Length > 0)
                    throw new InvalidOperationException($"Cultures already registered: {string.Join(", ", collisions)}.");
                foreach (var (culture, converter) in converters)
                {
                    if (duplicateCulturePolicy == DuplicateCulturePolicy.KeepExisting && CachedConfigurations.ContainsKey(culture))
                        continue;
                    CachedConfigurations[culture] = converter;
                    _cachedLanguageTypes[culture] = definitions[culture];
                }
            }
        }

        /// <summary>Trims whitespace from a culture identifier at registration/lookup boundaries.</summary>
        private static string NormalizeCulture(string culture) => culture.Trim();

        /// <summary>
        /// Parses and builds converter instances keyed by culture name without registering them in
        /// the global converter registry. Proceeds in two phases to guarantee atomicity:
        /// <list type="number">
        ///   <item><description>Resolve all <c>baseOn</c> inheritance chains (throws on cycle or missing base — nothing is committed).</description></item>
        ///   <item><description>Build converters from the resolved definitions (throws on invalid config — nothing is committed).</description></item>
        /// </list>
        /// Successfully read definitions may be reused by subsequent <see cref="ReadConfiguration"/>
        /// calls for cross-document inheritance, but are not visible to <see cref="RegisterConfigurations(IEnumerable{string})"/>.
        /// Definition resolution and publication are serialized with registration so a complete
        /// document becomes visible to later reads atomically.
        /// </summary>
        /// <param name="configuration">The XML configuration document.</param>
        /// <returns>A dictionary mapping culture names to converters.</returns>
        public static Dictionary<string, NumberToStringConverter> ReadConfiguration(string configuration)
        {
            lock (ConfigurationLock)
            {
                var previouslyLoadedDefinitions = new Dictionary<string, LanguageDefinition>(
                    _cachedLanguageTypes,
                    StringComparer.OrdinalIgnoreCase);
                foreach (var definition in _readConfigurationDefinitions)
                    previouslyLoadedDefinitions[definition.Key] = definition.Value;

                ConfigurationBatch batch = BuildConfiguration(
                    configuration,
                    schemaValidation: ConfigurationSchemaValidation.Validate,
                    previouslyLoadedDefinitions: previouslyLoadedDefinitions);
                foreach (var definition in batch.Definitions)
                    _readConfigurationDefinitions.TryAdd(definition.Key, definition.Value);
                return batch.Converters;
            }
        }

        /// <summary>Builds a configuration with an explicit schema policy for unit verification.</summary>
        /// <param name="configuration">The XML configuration document.</param>
        /// <param name="schemaValidation">The schema-validation policy.</param>
        internal static void BuildConfigurationForTesting(string configuration, ConfigurationSchemaValidation schemaValidation)
            => BuildConfiguration(configuration, schemaValidation: schemaValidation);

        /// <summary>Validates and deserializes one document without running cross-document semantic resolution.</summary>
        /// <param name="configuration">The XML configuration document.</param>
        internal static void ValidateConfigurationSchemaForTesting(string configuration)
            => DeserializeConfiguration(configuration, ConfigurationSchemaValidation.Validate);

        /// <summary>Deserializes a configuration through a secure, optionally schema-validating XML reader.</summary>
        private static NumbersXmlModel DeserializeConfiguration(string configuration, ConfigurationSchemaValidation schemaValidation)
        {
            ArgumentNullException.ThrowIfNull(configuration);
            if (schemaValidation == ConfigurationSchemaValidation.Validate)
                EnsureUniquePostProcessingSections(configuration);
            XmlReaderSettings settings = new()
            {
                DtdProcessing = DtdProcessing.Prohibit,
                XmlResolver = null
            };
            if (schemaValidation == ConfigurationSchemaValidation.Validate)
            {
                settings.ValidationType = ValidationType.Schema;
                settings.Schemas = ConfigurationSchemas.Value;
            }

            using StringReader textReader = new(configuration);
            using XmlReader xmlReader = XmlReader.Create(textReader, settings);
            try
            {
                return (NumbersXmlModel?)ConfigurationSerializer.Deserialize(xmlReader)
                    ?? throw new InvalidOperationException("The configuration document did not produce a model.");
            }
            catch (InvalidOperationException exception) when (exception.InnerException is XmlSchemaValidationException schemaException)
            {
                ExceptionDispatchInfo.Capture(schemaException).Throw();
                throw;
            }
        }

        /// <summary>
        /// Rejects repeated order-independent language sections that XSD 1.0 cannot constrain
        /// individually inside a repeating <c>xs:choice</c>.
        /// </summary>
        /// <param name="configuration">The XML configuration document.</param>
        private static void EnsureUniquePostProcessingSections(string configuration)
        {
            HashSet<string> orderIndependentSections =
            [
                "Replacements", "Exceptions", "LanguageSpecifics", "Fractions", "DecimalDigits", "Ordinals",
                "Variants", "YearFormat", "Multiplicatives", "TimeUnits", "ClockTime", "DateFormat"
            ];
            HashSet<string>? seenSections = null;
            using StringReader textReader = new(configuration);
            using XmlReader reader = XmlReader.Create(textReader, new XmlReaderSettings
            {
                DtdProcessing = DtdProcessing.Prohibit,
                XmlResolver = null
            });
            while (reader.Read())
            {
                if (reader.NodeType != XmlNodeType.Element)
                    continue;
                if (reader.Depth == 1 && reader.LocalName == "Language")
                {
                    seenSections = new HashSet<string>(StringComparer.Ordinal);
                    continue;
                }
                if (reader.Depth != 2 || seenSections is null || !orderIndependentSections.Contains(reader.LocalName))
                    continue;
                if (seenSections.Add(reader.LocalName))
                    continue;

                IXmlLineInfo lineInfo = (IXmlLineInfo)reader;
                throw new XmlSchemaValidationException(
                    $"The language section '{reader.LocalName}' may occur only once.",
                    null,
                    lineInfo.LineNumber,
                    lineInfo.LinePosition);
            }
        }

        /// <summary>Loads and compiles the embedded number-conversion schema.</summary>
        private static XmlSchemaSet CreateConfigurationSchemas()
        {
            const string resourceName = "Utils.NumberToString.NumberConvertionConfiguration.xsd";
            using Stream schemaStream = typeof(NumberToStringConverter).Assembly.GetManifestResourceStream(resourceName)
                ?? throw new InvalidOperationException($"Embedded configuration schema '{resourceName}' was not found.");
            using XmlReader schemaReader = XmlReader.Create(schemaStream, new XmlReaderSettings
            {
                DtdProcessing = DtdProcessing.Prohibit,
                XmlResolver = null
            });
            XmlSchemaSet schemas = new() { XmlResolver = null };
            schemas.Add("Utils/NumberConvertionConfiguration.xsd", schemaReader);
            schemas.Compile();
            return schemas;
        }

        /// <summary>Builds one configuration document without publishing converters.</summary>
        private static ConfigurationBatch BuildConfiguration(
            string configuration,
            IReadOnlyDictionary<string, LanguageDefinition>? inheritedBatchDefinitions = null,
            ConfigurationSchemaValidation schemaValidation = ConfigurationSchemaValidation.Validate,
            IReadOnlyDictionary<string, LanguageDefinition>? previouslyLoadedDefinitions = null,
            IReadOnlyDictionary<string, LanguageDefinition>? authoritativeBaseDefinitions = null)
        {
            NumbersXmlModel obj = DeserializeConfiguration(configuration, schemaValidation);

            var languageModels = obj.Languages ?? new List<LanguageXmlModel>();

            // Project each XML model onto an internal definition that carries explicit-presence
            // information (Optional<T>) for the value-type attributes.
            var definitions = new List<LanguageDefinition>(languageModels.Count);
            foreach (var model in languageModels)
                definitions.Add(ToDefinition(model));

            // Build a within-document lookup so baseOn can reference any language in this
            // document regardless of declaration order (case-insensitive culture keys).
            var docLanguages = new Dictionary<string, LanguageDefinition>(StringComparer.OrdinalIgnoreCase);
            foreach (var def in definitions)
                foreach (var culture in def.Cultures)
                    docLanguages.TryAdd(NormalizeCulture(culture), def);

            // Phase 1 — resolve all languages. Keep resolved definitions in local dictionaries so
            // nothing is committed to the shared cache until every language in this document
            // has been resolved successfully (atomicity).
            var resolvedDefinitions = new List<LanguageDefinition>(definitions.Count);
            var localCacheAdditions = new Dictionary<string, LanguageDefinition>(StringComparer.OrdinalIgnoreCase);
            if (inheritedBatchDefinitions != null)
                foreach (var entry in inheritedBatchDefinitions)
                    localCacheAdditions.Add(entry.Key, entry.Value);
            var currentDefinitions = new Dictionary<string, LanguageDefinition>(StringComparer.OrdinalIgnoreCase);

            foreach (var definition in definitions)
            {
                LanguageDefinition resolved;
                if (string.IsNullOrEmpty(definition.BaseOn))
                {
                    resolved = definition;
                }
                else
                {
                    // Pass both the document-local map and the accumulating local cache so that
                    // languages resolved earlier in this document are available as bases.
                    resolved = ResolveLanguage(
                        definition,
                        docLanguages,
                        localCacheAdditions,
                        previouslyLoadedDefinitions ?? _cachedLanguageTypes,
                        authoritativeBaseDefinitions,
                        new HashSet<string>(StringComparer.OrdinalIgnoreCase),
                        new List<string>());
                }

                resolvedDefinitions.Add(resolved);

                // Stage resolved definition into the local cache so later languages in this document
                // can inherit from it via baseOn without hitting the global cache yet.
                foreach (var culture in resolved.Cultures)
                {
                    string normalizedCulture = NormalizeCulture(culture);
                    localCacheAdditions.TryAdd(normalizedCulture, resolved);
                    if (!currentDefinitions.TryAdd(normalizedCulture, resolved))
                        throw new InvalidOperationException($"Duplicate normalized culture '{normalizedCulture}' in configuration document.");
                }
            }

            // Phase 2 — all resolutions succeeded; build the public language types and converters
            // (may throw if the language configuration is invalid, e.g. missing scale, bad variant
            // reference). Converters are constructed before committing to _cachedLanguageTypes: if
            // ReadConverter throws, no partial state is published to the global cache.
            var result = new Dictionary<string, NumberToStringConverter>();
            foreach (var resolved in resolvedDefinitions)
            {
                var language = BuildResolvedLanguage(resolved);
                foreach (var culture in resolved.Cultures)
                {
                    var key = NormalizeCulture(culture);
                    ValidateResolvedLanguage(language, key);
                    if (!result.TryAdd(key, ReadConverter(language, key)))
                        throw new InvalidOperationException($"Duplicate normalized culture '{key}' in configuration document.");
                }
            }

            return new ConfigurationBatch(result, currentDefinitions);
        }

        private sealed record ConfigurationBatch(
            Dictionary<string, NumberToStringConverter> Converters,
            Dictionary<string, LanguageDefinition> Definitions);

        /// <summary>
        /// Splits a <c>baseOn</c> attribute value into individual culture keys.
        /// Commas are the separator; each token is trimmed.
        /// </summary>
        private static IReadOnlyList<string> ParseBaseOnKeys(string baseOn)
        {
            var keys = new List<string>();
            foreach (var part in baseOn.Split(','))
            {
                var key = NormalizeCulture(part);
                if (key.Length > 0)
                    keys.Add(key);
            }
            return keys;
        }

        /// <summary>
        /// Fully resolves a language by recursively resolving all its <c>baseOn</c> bases,
        /// then merging them in order (earlier bases have lower priority) and finally
        /// overlaying the child's own settings on top.
        /// </summary>
        /// <param name="child">The language to resolve.</param>
        /// <param name="docLanguages">All raw (unresolved) languages in the current document.</param>
        /// <param name="localCache">Resolved languages accumulated so far within this document.</param>
        /// <param name="previouslyLoadedDefinitions">Definitions registered before this document.</param>
        /// <param name="authoritativeBaseDefinitions">Effective definitions that must take priority over later batch candidates.</param>
        /// <param name="visiting">Culture keys currently on the resolution stack (cycle detection).</param>
        /// <param name="resolutionPath">Ordered list of keys on the stack (for error messages).</param>
        /// <returns>A fully resolved <see cref="LanguageType"/> with all inherited settings merged in.</returns>
        private static LanguageDefinition ResolveLanguage(
            LanguageDefinition child,
            IReadOnlyDictionary<string, LanguageDefinition> docLanguages,
            IReadOnlyDictionary<string, LanguageDefinition> localCache,
            IReadOnlyDictionary<string, LanguageDefinition> previouslyLoadedDefinitions,
            IReadOnlyDictionary<string, LanguageDefinition>? authoritativeBaseDefinitions,
            HashSet<string> visiting,
            List<string> resolutionPath)
        {
            // Use the first culture name as the canonical key for this node.
            string childKey = child.Cultures.Count > 0
                ? NormalizeCulture(child.Cultures[0])
                : string.Empty;

            if (!visiting.Add(childKey))
            {
                string path = string.Join(" → ", resolutionPath) + " → " + childKey;
                throw new InvalidOperationException(
                    $"Language configuration error: baseOn cycle detected: {path}.");
            }
            resolutionPath.Add(childKey);

            try
            {
                // Build the accumulated inherited definition by merging bases left-to-right
                // (later base has higher priority than earlier base; child is highest).
                LanguageDefinition accumulated = CreateEmptyLanguageDefinition();

                if (!string.IsNullOrEmpty(child.BaseOn))
                {
                    var baseKeys = ParseBaseOnKeys(child.BaseOn);
                    foreach (var baseKey in baseKeys)
                    {
                        LanguageDefinition resolvedBase = FindAndResolveBase(
                            baseKey, docLanguages, localCache, previouslyLoadedDefinitions,
                            authoritativeBaseDefinitions, visiting, resolutionPath);
                        accumulated = MergeLanguageDefinition(inherited: accumulated, overriding: resolvedBase);
                    }
                }

                return MergeLanguageDefinition(inherited: accumulated, overriding: child);
            }
            finally
            {
                visiting.Remove(childKey);
                resolutionPath.RemoveAt(resolutionPath.Count - 1);
            }
        }

        /// <summary>
        /// Locates a base language by its culture key and returns it fully resolved.
        /// <para>
        /// Lookup order (except for registered cultures made authoritative by KeepExisting):
        /// <list type="number">
        ///   <item><description><paramref name="docLanguages"/> — declared raw in this document; resolved recursively with full cycle detection.</description></item>
        ///   <item><description><paramref name="localCache"/> — already resolved in an earlier document of the current batch.</description></item>
        ///   <item><description><see cref="_cachedLanguageTypes"/> — resolved in a previously loaded document (cross-document inheritance).</description></item>
        /// </list>
        /// A locally declared language always shadows a same-name entry in the global cache, which
        /// prevents a cached definition from masking a cycle that exists in the current document.
        /// </para>
        /// </summary>
        /// <param name="baseKey">The normalized culture key to locate.</param>
        /// <param name="docLanguages">Raw definitions in the current document.</param>
        /// <param name="localCache">Resolved definitions staged by the current batch.</param>
        /// <param name="previouslyLoadedDefinitions">Definitions registered before the current batch.</param>
        /// <param name="authoritativeBaseDefinitions">Effective definitions that take priority over later candidates.</param>
        /// <param name="visiting">Culture keys on the current resolution path.</param>
        /// <param name="resolutionPath">Ordered culture keys used for cycle diagnostics.</param>
        /// <returns>The fully resolved base definition.</returns>
        private static LanguageDefinition FindAndResolveBase(
            string baseKey,
            IReadOnlyDictionary<string, LanguageDefinition> docLanguages,
            IReadOnlyDictionary<string, LanguageDefinition> localCache,
            IReadOnlyDictionary<string, LanguageDefinition> previouslyLoadedDefinitions,
            IReadOnlyDictionary<string, LanguageDefinition>? authoritativeBaseDefinitions,
            HashSet<string> visiting,
            List<string> resolutionPath)
        {
            // KeepExisting makes the effective global or earlier-batch definition authoritative
            // during resolution, so dependants cannot inherit a discarded candidate.
            if (authoritativeBaseDefinitions?.TryGetValue(baseKey, out LanguageDefinition? authoritativeBase) == true)
                return authoritativeBase;

            // 1. Declared raw in this document — resolve recursively.
            //    Document-local definitions take priority over the global cache so that a local
            //    definition of a same-named culture is used (and cycles are always detected even
            //    when an older version of the same culture exists in _cachedLanguageTypes).
            if (docLanguages.TryGetValue(baseKey, out LanguageDefinition? rawBase))
                return ResolveLanguage(rawBase, docLanguages, localCache, previouslyLoadedDefinitions, authoritativeBaseDefinitions, visiting, resolutionPath);

            // 2. Resolved in an earlier document of the current batch.
            if (localCache.TryGetValue(baseKey, out LanguageDefinition? cachedInBatch))
                return cachedInBatch;

            // 3. Resolved in a previously loaded document (cross-document inheritance).
            if (previouslyLoadedDefinitions.TryGetValue(baseKey, out LanguageDefinition? globalBase))
                return globalBase;

            throw new InvalidOperationException(
                $"Language configuration error: baseOn culture \"{baseKey}\" was not found. " +
                $"Ensure the base language is declared in the same document or loaded before this one.");
        }

        /// <summary>
        /// Projects an XML model onto an internal <see cref="LanguageDefinition"/>, translating the
        /// presence-sensitive <c>groupSize</c> attribute into an <see cref="Optional{T}"/> and the
        /// nested number scale into a <see cref="NumberScaleDefinition"/>.
        /// </summary>
        private static LanguageDefinition ToDefinition(LanguageXmlModel model) => new()
        {
            Groups = SelectDefaultGroups(model),
            ScaleScopedGroups = model.GroupsElements?.Where(g => g?.OnScale != null).ToList() is { Count: > 0 } scoped ? scoped : null,
            MultiplierPosition = model.MultiplierPosition,
            Cultures = model.Cultures is { Count: > 0 }
                ? model.Cultures
                : (IReadOnlyList<string>)[],
            BaseOn = model.BaseOn,
            GroupSize = model.GroupSizeSpecified ? Optional<int>.Of(model.GroupSize) : Optional<int>.Unspecified,
            GroupPattern = model.GroupPattern,
            Separator = model.Separator,
            GroupSeparator = model.GroupSeparator,
            Zero = model.Zero,
            Minus = model.Minus,
            DecimalSeparator = model.DecimalSeparator,
            FractionSeparator = model.FractionSeparator,
            MaxNumber = model.MaxNumber,
            DecimalDigitByDigitMaxDigits = model.DecimalDigitByDigitMaxDigits,
            MixedFractionSeparator = model.MixedFractionSeparator,
            Exceptions = model.Exceptions,
            NumberScale = ToNumberScaleDefinition(model.NumberScale),
            Replacements = model.Replacements,
            LanguageSpecificsTypeName = model.LanguageSpecificsTypeName,
            Fractions = model.Fractions,
            DecimalDigits = model.DecimalDigits,
            Ordinals = model.Ordinals,
            Variants = model.Variants,
            YearFormat = model.YearFormat,
            // XmlSerializer materializes an absent <Trigger> list as an empty one: treat it as absent so that a
            // baseOn child inherits its base's triggers (NTS-09). A child declaring triggers replaces the base's list.
            Triggers = model.Triggers is { Count: > 0 } ? model.Triggers : null,
            Multiplicatives = model.Multiplicatives,
            GroupConnector = model.GroupConnector,
            GroupConnectorThresholdString = model.GroupConnectorThresholdString,
            IntraGroupConnector = model.IntraGroupConnector,
            IntraGroupConnectorThresholdString = model.IntraGroupConnectorThresholdString,
            ScaleConnector = model.ScaleConnector,
            ScaleConnectorThresholdString = model.ScaleConnectorThresholdString,
            ScaleConnectorRules = model.ScaleConnectorRules,
            FinalComponentConnector = model.FinalComponentConnector,
            FinalGroupConnector = model.FinalGroupConnector,
            InternalZeroGroupString = model.InternalZeroGroupString,
            Currency = model.Currency,
            TimeUnits = model.TimeUnits,
            ClockTime = model.ClockTime,
            DateFormat = model.DateFormat,
        };

        /// <summary>
        /// Returns the default tables of a language model: its single <c>&lt;Groups&gt;</c> element
        /// without <c>onScale</c>, or <see langword="null"/> when it declares none (inherited or missing).
        /// </summary>
        /// <param name="model">The XML language model.</param>
        /// <returns>The default tables, or <see langword="null"/>.</returns>
        /// <exception cref="InvalidOperationException">Several default <c>&lt;Groups&gt;</c> are declared.</exception>
        private static GroupsListType? SelectDefaultGroups(LanguageXmlModel model)
        {
            var defaults = model.GroupsElements?.Where(g => g != null && g.OnScale == null).ToList() ?? [];
            if (defaults.Count > 1)
                throw new InvalidOperationException(
                    $"Language configuration error ({string.Join(", ", model.Cultures ?? [])}): more than one <Groups> without onScale; " +
                    "a language declares one default <Groups> and optional <Groups onScale=\"…\"> tables.");
            return defaults.Count == 1 ? defaults[0] : null;
        }

        /// <summary>
        /// Merges inherited and overriding scale-scoped tables by range: an overriding table whose range is
        /// identical to an inherited one replaces it, a new disjoint range is added, and any other overlap
        /// is rejected rather than resolved implicitly. Ranges are compared in canonical form, so
        /// <c>1..2</c> and <c>1,2</c> are the same range.
        /// </summary>
        /// <param name="inherited">The base language tables, or <see langword="null"/>.</param>
        /// <param name="overriding">The derived language tables, or <see langword="null"/>.</param>
        /// <returns>The merged tables, or <see langword="null"/> when neither side declares any.</returns>
        /// <exception cref="InvalidOperationException">An overriding range crosses an inherited one.</exception>
        private static List<GroupsListType>? MergeScaleScopedGroups(List<GroupsListType>? inherited, List<GroupsListType>? overriding)
        {
            if (overriding is not { Count: > 0 }) return inherited;
            if (inherited is not { Count: > 0 }) return overriding;
            var merged = new List<GroupsListType>(inherited);
            foreach (var child in overriding)
            {
                // Malformed ranges are reported with their position by the converter's own validation.
                if (!TryParseScopedRange(child.OnScale, out var childRange)) { merged.Add(child); continue; }
                string childCanonical = childRange.ToString(null, CultureInfo.InvariantCulture)!;
                for (int i = merged.Count - 1; i >= 0; i--)
                {
                    if (!inherited.Contains(merged[i]) || !TryParseScopedRange(merged[i].OnScale, out var parentRange)) continue;
                    if (parentRange.ToString(null, CultureInfo.InvariantCulture) == childCanonical)
                        merged.RemoveAt(i);
                    else if (!IsEmptyRange(parentRange & childRange))
                        throw new InvalidOperationException(
                            $"Language configuration error: the derived <Groups onScale=\"{child.OnScale}\"> overlaps the inherited <Groups onScale=\"{merged[i].OnScale}\"> " +
                            "without being identical; redeclare the inherited range exactly to replace it.");
                }
                merged.Add(child);
            }
            return merged;

            static bool TryParseScopedRange(string? expression, out IntRange<long> range)
            {
                range = null!;
                if (string.IsNullOrWhiteSpace(expression)) return false;
                try
                {
                    range = ParseRangeExpression(expression);
                    return true;
                }
                catch (Exception exception) when (exception is FormatException or OverflowException or ArgumentException or InvalidOperationException)
                {
                    return false;
                }
            }
        }

        /// <summary>
        /// Projects a number-scale XML model onto an internal <see cref="NumberScaleDefinition"/>,
        /// translating the presence-sensitive <c>firstLetterUpperCase</c> and <c>startIndex</c>
        /// attributes into <see cref="Optional{T}"/> values.
        /// </summary>
        private static NumberScaleDefinition? ToNumberScaleDefinition(NumberScaleXmlModel? model)
        {
            if (model == null) return null;
            return new NumberScaleDefinition
            {
                FirstLetterUpperCase = model.FirstLetterUpperCaseSpecified
                    ? Optional<bool>.Of(model.FirstLetterUpperCase)
                    : Optional<bool>.Unspecified,
                VoidGroup = model.VoidGroup,
                GroupSeparator = model.GroupSeparator,
                SuffixSeparator = model.SuffixSeparator,
                MultiplierSeparator = model.MultiplierSeparator,
                StartIndex = model.StartIndexSpecified
                    ? Optional<int>.Of(model.StartIndex)
                    : Optional<int>.Unspecified,
                PairedScalesFrom = model.PairedScalesFromSpecified
                    ? Optional<int>.Of(model.PairedScalesFrom)
                    : Optional<int>.Unspecified,
                StaticNames = model.StaticNames,
                Scale0Prefixes = model.Scale0Prefixes,
                UnitsPrefixes = model.UnitsPrefixes,
                TensPrefixes = model.TensPrefixes,
                HundredsPrefixes = model.HundredsPrefixes,
                Suffixes = model.Suffixes,
                ScaleForms = model.ScaleForms,
                GeneratedScaleForms = model.GeneratedScaleForms,
            };
        }

        /// <summary>
        /// Returns an <see cref="Optional{T}"/> that prefers an explicitly specified
        /// <paramref name="overriding"/> value and otherwise falls back to <paramref name="inherited"/>.
        /// An explicit <c>false</c>/<c>0</c> overrides an inherited value; only an unspecified
        /// override inherits.
        /// </summary>
        private static Optional<T> MergeOptional<T>(Optional<T> inherited, Optional<T> overriding) =>
            overriding.IsSpecified ? overriding : inherited;

        /// <summary>
        /// Returns a blank <see cref="LanguageDefinition"/> used as the accumulator seed when
        /// merging multiple inherited bases. Every field is unspecified/null so that the
        /// first real base's values are picked up unchanged.
        /// </summary>
        private static LanguageDefinition CreateEmptyLanguageDefinition() => new()
        {
            Cultures = [],
            BaseOn = null,
            GroupSize = Optional<int>.Unspecified,
        };

        /// <summary>
        /// Returns a new <see cref="LanguageDefinition"/> where <paramref name="overriding"/> values
        /// replace corresponding fields of <paramref name="inherited"/>.
        /// Only an absent value inherits from base; an explicitly declared value always overrides,
        /// including <see langword="false"/>, zero, an empty string, or an explicitly empty
        /// collection. For <see cref="OrdinalsType"/>, exceptions and word-rules are merged
        /// element-by-element so a child can extend rather than replace the base's ordinal
        /// configuration.
        /// </summary>
        private static LanguageDefinition MergeLanguageDefinition(LanguageDefinition inherited, LanguageDefinition overriding) =>
            new()
            {
                Cultures = overriding.Cultures.Count > 0 ? overriding.Cultures : inherited.Cultures,
                BaseOn = null,
                GroupSize = MergeOptional(inherited.GroupSize, overriding.GroupSize),
                GroupPattern = overriding.GroupPattern ?? inherited.GroupPattern,
                Separator = overriding.Separator ?? inherited.Separator,
                GroupSeparator = overriding.GroupSeparator ?? inherited.GroupSeparator,
                Zero = overriding.Zero ?? inherited.Zero,
                Minus = overriding.Minus ?? inherited.Minus,
                DecimalSeparator = overriding.DecimalSeparator ?? inherited.DecimalSeparator,
                FractionSeparator = overriding.FractionSeparator ?? inherited.FractionSeparator,
                MaxNumber = overriding.MaxNumber ?? inherited.MaxNumber,
                DecimalDigitByDigitMaxDigits = overriding.DecimalDigitByDigitMaxDigits ?? inherited.DecimalDigitByDigitMaxDigits,
                MixedFractionSeparator = overriding.MixedFractionSeparator ?? inherited.MixedFractionSeparator,
                Groups = overriding.Groups ?? inherited.Groups,
                ScaleScopedGroups = MergeScaleScopedGroups(inherited.ScaleScopedGroups, overriding.ScaleScopedGroups),
                MultiplierPosition = overriding.MultiplierPosition ?? inherited.MultiplierPosition,
                Exceptions = overriding.Exceptions ?? inherited.Exceptions,
                NumberScale = MergeNumberScaleDefinition(inherited.NumberScale, overriding.NumberScale),
                Replacements = overriding.Replacements ?? inherited.Replacements,
                LanguageSpecificsTypeName = overriding.LanguageSpecificsTypeName != null
                    ? overriding.LanguageSpecificsTypeName : inherited.LanguageSpecificsTypeName,
                Fractions = overriding.Fractions ?? inherited.Fractions,
                DecimalDigits = overriding.DecimalDigits ?? inherited.DecimalDigits,
                Ordinals = MergeOrdinalsType(inherited.Ordinals, overriding.Ordinals),
                Variants = overriding.Variants ?? inherited.Variants,
                YearFormat = overriding.YearFormat ?? inherited.YearFormat,
                Triggers = overriding.Triggers ?? inherited.Triggers,
                Multiplicatives = overriding.Multiplicatives ?? inherited.Multiplicatives,
                GroupConnector = overriding.GroupConnector ?? inherited.GroupConnector,
                GroupConnectorThresholdString = overriding.GroupConnectorThresholdString ?? inherited.GroupConnectorThresholdString,
                IntraGroupConnector = overriding.IntraGroupConnector ?? inherited.IntraGroupConnector,
                IntraGroupConnectorThresholdString = overriding.IntraGroupConnectorThresholdString ?? inherited.IntraGroupConnectorThresholdString,
                ScaleConnector = overriding.ScaleConnector ?? inherited.ScaleConnector,
                ScaleConnectorThresholdString = overriding.ScaleConnectorThresholdString ?? inherited.ScaleConnectorThresholdString,
                ScaleConnectorRules = overriding.ScaleConnectorRules ?? inherited.ScaleConnectorRules,
                FinalComponentConnector = overriding.FinalComponentConnector ?? inherited.FinalComponentConnector,
                FinalGroupConnector = overriding.FinalGroupConnector ?? inherited.FinalGroupConnector,
                InternalZeroGroupString = overriding.InternalZeroGroupString ?? inherited.InternalZeroGroupString,
                Currency = overriding.Currency ?? inherited.Currency,
                TimeUnits = overriding.TimeUnits ?? inherited.TimeUnits,
                ClockTime = overriding.ClockTime ?? inherited.ClockTime,
                DateFormat = overriding.DateFormat ?? inherited.DateFormat,
            };

        /// <summary>
        /// Merges two <see cref="OrdinalsType"/> instances. When <paramref name="childOrdinals"/> is
        /// <see langword="null"/>, the base is returned unchanged. Otherwise ordinal exceptions and
        /// word-rules from the base are merged with those from the child (child values win on conflict,
        /// new values are added), OrdinalStem rules are merged the same way keyed by their <c>from</c>
        /// ending, while suffix, prefix, removeTrailing, and OrdinalVariants are
        /// overridden only when the child provides them explicitly.
        /// </summary>
        private static OrdinalsType? MergeOrdinalsType(OrdinalsType? baseOrdinals, OrdinalsType? childOrdinals)
        {
            if (childOrdinals == null) return baseOrdinals;
            if (baseOrdinals == null) return childOrdinals;

            // Merge OrdinalExceptions: base list, child overrides matching values, new values appended.
            var mergedExceptions = new List<OrdinalExceptionType>(baseOrdinals.Exceptions ?? []);
            foreach (var childExc in childOrdinals.Exceptions ?? [])
            {
                var existing = mergedExceptions.FirstOrDefault(e => e.Value == childExc.Value);
                if (existing != null) mergedExceptions.Remove(existing);
                mergedExceptions.Add(childExc);
            }

            // Merge OrdinalRules: base list, child overrides matching "from" keys, new rules appended.
            var mergedRules = new List<OrdinalRuleType>(baseOrdinals.Rules ?? []);
            foreach (var childRule in childOrdinals.Rules ?? [])
            {
                var existing = mergedRules.FirstOrDefault(r =>
                    string.Equals(r.From, childRule.From, StringComparison.Ordinal));
                if (existing != null) mergedRules.Remove(existing);
                mergedRules.Add(childRule);
            }

            // Merge OrdinalStem rules: base rules whose "from" ending the child redeclares are dropped,
            // then every child rule is appended as-is, so a duplicate inside the child itself still
            // reaches the converter and is rejected there instead of being silently hidden.
            var childStems = childOrdinals.Stems ?? [];
            var childEndings = new HashSet<string?>(childStems.Select(s => s.From), StringComparer.Ordinal);
            var mergedStems = (baseOrdinals.Stems ?? [])
                .Where(s => !childEndings.Contains(s.From))
                .Concat(childStems)
                .ToList();

            return new OrdinalsType
            {
                Suffix = childOrdinals.Suffix ?? baseOrdinals.Suffix,
                RemoveTrailing = childOrdinals.RemoveTrailing ?? baseOrdinals.RemoveTrailing,
                Prefix = childOrdinals.Prefix ?? baseOrdinals.Prefix,
                Exceptions = mergedExceptions,
                Rules = mergedRules,
                Stems = mergedStems,
                // Like the cardinal Replacements, a derived language declaring ordinal replacements
                // replaces the inherited list; otherwise the list is inherited.
                Replacements = childOrdinals.Replacements is { Count: > 0 } ? childOrdinals.Replacements : baseOrdinals.Replacements,
                // Scale and composition rules are keyed by possibly overlapping ranges, so they are not
                // merged rule by rule: a child declaring any rule of a kind replaces the inherited list of
                // that kind (and the converter then rejects overlaps inside it); otherwise it is inherited.
                ScaleRules = childOrdinals.ScaleRules is { Count: > 0 } ? childOrdinals.ScaleRules : baseOrdinals.ScaleRules,
                CompositionRules = childOrdinals.CompositionRules is { Count: > 0 } ? childOrdinals.CompositionRules : baseOrdinals.CompositionRules,
                OrdinalVariantsContainer = childOrdinals.OrdinalVariantsContainer ?? baseOrdinals.OrdinalVariantsContainer,
            };
        }

        /// <summary>
        /// Merges two <see cref="NumberScaleDefinition"/> instances field by field so that a derived
        /// language can override individual sub-sections (e.g., <c>StaticNames</c>, <c>Suffixes</c>)
        /// while inheriting the rest (e.g., prefix tables) from the base language.
        /// Reference fields use <see langword="null"/> as the absent marker; the two value-type
        /// fields use <see cref="Optional{T}"/> so an explicit <c>false</c> for
        /// <c>FirstLetterUpperCase</c> and <c>0</c> for <c>StartIndex</c> override the inherited value.
        /// </summary>
        private static NumberScaleDefinition? MergeNumberScaleDefinition(NumberScaleDefinition? inherited, NumberScaleDefinition? overriding)
        {
            if (overriding == null) return inherited;
            if (inherited == null) return overriding;
            return new NumberScaleDefinition
            {
                FirstLetterUpperCase = MergeOptional(inherited.FirstLetterUpperCase, overriding.FirstLetterUpperCase),
                VoidGroup = overriding.VoidGroup ?? inherited.VoidGroup,
                GroupSeparator = overriding.GroupSeparator ?? inherited.GroupSeparator,
                SuffixSeparator = overriding.SuffixSeparator ?? inherited.SuffixSeparator,
                // Presence-sensitive: an explicit "" is a valid junction and replaces the inherited value.
                MultiplierSeparator = overriding.MultiplierSeparator ?? inherited.MultiplierSeparator,
                StartIndex = MergeOptional(inherited.StartIndex, overriding.StartIndex),
                PairedScalesFrom = MergeOptional(inherited.PairedScalesFrom, overriding.PairedScalesFrom),
                StaticNames = overriding.StaticNames ?? inherited.StaticNames,
                Scale0Prefixes = overriding.Scale0Prefixes ?? inherited.Scale0Prefixes,
                UnitsPrefixes = overriding.UnitsPrefixes ?? inherited.UnitsPrefixes,
                TensPrefixes = overriding.TensPrefixes ?? inherited.TensPrefixes,
                HundredsPrefixes = overriding.HundredsPrefixes ?? inherited.HundredsPrefixes,
                Suffixes = overriding.Suffixes ?? inherited.Suffixes,
                ScaleForms = MergeScaleForms(inherited.ScaleForms, overriding.ScaleForms),
                GeneratedScaleForms = MergeGeneratedScaleForms(inherited.GeneratedScaleForms, overriding.GeneratedScaleForms),
            };
        }

        /// <summary>
        /// Merges inherited and overriding <c>&lt;GeneratedScaleForm&gt;</c> entries by suffix index, like
        /// <see cref="MergeScaleForms"/> by scale index: an overriding entry replaces the inherited entry of
        /// the same suffix, other inherited entries are kept, and every overriding entry is kept as-is so a
        /// duplicate declared by the overriding language itself still reaches validation.
        /// </summary>
        /// <param name="inherited">The base language entries, or <see langword="null"/>.</param>
        /// <param name="overriding">The derived language entries, or <see langword="null"/>.</param>
        /// <returns>The merged entries, or <see langword="null"/> when neither side declares any.</returns>
        private static List<GeneratedScaleFormEntry>? MergeGeneratedScaleForms(List<GeneratedScaleFormEntry>? inherited, List<GeneratedScaleFormEntry>? overriding)
        {
            if (overriding is not { Count: > 0 }) return inherited;
            if (inherited is not { Count: > 0 }) return overriding;
            var overridden = new HashSet<int>(overriding.Select(e => e.Suffix));
            return [.. inherited.Where(e => !overridden.Contains(e.Suffix)), .. overriding];
        }

        /// <summary>
        /// Merges inherited and overriding <c>&lt;ScaleForm&gt;</c> entries by scale index: an
        /// overriding entry replaces the inherited entry of the same scale, other inherited entries
        /// are kept and new ones are appended. Every overriding entry is kept as-is, so a duplicate
        /// scale declared by the overriding language itself still reaches validation.
        /// </summary>
        /// <param name="inherited">The base language entries, or <see langword="null"/>.</param>
        /// <param name="overriding">The derived language entries, or <see langword="null"/>.</param>
        /// <returns>The merged entries, or <see langword="null"/> when neither side declares any.</returns>
        private static List<ScaleFormEntry>? MergeScaleForms(List<ScaleFormEntry>? inherited, List<ScaleFormEntry>? overriding)
        {
            if (overriding is not { Count: > 0 }) return inherited;
            if (inherited is not { Count: > 0 }) return overriding;
            var overridden = new HashSet<int>(overriding.Select(e => e.Scale));
            return [.. inherited.Where(e => !overridden.Contains(e.Scale)), .. overriding];
        }

        /// <summary>
        /// Builds the public <see cref="LanguageType"/> from a fully resolved
        /// <see cref="LanguageDefinition"/>. Absent value-type fields collapse to their historical
        /// defaults (<c>GroupSize</c> = 3, <c>StartIndex</c> = 0, <c>FirstLetterUpperCase</c> = false)
        /// so the public model stays free of nullable/technical members.
        /// </summary>
        private static LanguageType BuildResolvedLanguage(LanguageDefinition definition) => new()
        {
            Cultures = definition.Cultures.ToList(),
            BaseOn = null,
            GroupSize = definition.GroupSize.GetValueOrDefault(3),
            GroupPattern = definition.GroupPattern,
            Separator = definition.Separator,
            GroupSeparator = definition.GroupSeparator,
            Zero = definition.Zero,
            Minus = definition.Minus,
            DecimalSeparator = definition.DecimalSeparator,
            FractionSeparator = definition.FractionSeparator,
            MaxNumber = definition.MaxNumber,
            DecimalDigitByDigitMaxDigits = definition.DecimalDigitByDigitMaxDigits,
            MixedFractionSeparator = definition.MixedFractionSeparator,
            Groups = definition.Groups,
            ScaleScopedGroups = definition.ScaleScopedGroups,
            MultiplierPosition = definition.MultiplierPosition,
            Exceptions = definition.Exceptions,
            NumberScale = BuildNumberScale(definition.NumberScale),
            Replacements = definition.Replacements,
            LanguageSpecificsTypeName = definition.LanguageSpecificsTypeName,
            Fractions = definition.Fractions,
            DecimalDigits = definition.DecimalDigits,
            Ordinals = definition.Ordinals,
            Variants = definition.Variants,
            YearFormat = definition.YearFormat,
            Triggers = definition.Triggers,
            Multiplicatives = definition.Multiplicatives,
            GroupConnector = definition.GroupConnector,
            GroupConnectorThresholdString = definition.GroupConnectorThresholdString,
            IntraGroupConnector = definition.IntraGroupConnector,
            IntraGroupConnectorThresholdString = definition.IntraGroupConnectorThresholdString,
            ScaleConnector = definition.ScaleConnector,
            ScaleConnectorThresholdString = definition.ScaleConnectorThresholdString,
            ScaleConnectorRules = definition.ScaleConnectorRules,
            FinalComponentConnector = definition.FinalComponentConnector,
            FinalGroupConnector = definition.FinalGroupConnector,
            InternalZeroGroupString = definition.InternalZeroGroupString,
            Currency = definition.Currency,
            TimeUnits = definition.TimeUnits,
            ClockTime = definition.ClockTime,
            DateFormat = definition.DateFormat,
        };

        /// <summary>
        /// Builds the public <see cref="NumberScaleType"/> from a resolved
        /// <see cref="NumberScaleDefinition"/>, collapsing the two <see cref="Optional{T}"/> fields
        /// to their historical defaults when absent.
        /// </summary>
        private static NumberScaleType? BuildNumberScale(NumberScaleDefinition? definition)
        {
            if (definition == null) return null;
            return new NumberScaleType
            {
                FirstLetterUpperCase = definition.FirstLetterUpperCase.GetValueOrDefault(false),
                VoidGroup = definition.VoidGroup,
                GroupSeparator = definition.GroupSeparator,
                SuffixSeparator = definition.SuffixSeparator,
                MultiplierSeparator = definition.MultiplierSeparator,
                StartIndex = definition.StartIndex.GetValueOrDefault(0),
                PairedScalesFrom = definition.PairedScalesFrom.GetValueOrDefault(0),
                StaticNames = definition.StaticNames,
                Scale0Prefixes = definition.Scale0Prefixes,
                UnitsPrefixes = definition.UnitsPrefixes,
                TensPrefixes = definition.TensPrefixes,
                HundredsPrefixes = definition.HundredsPrefixes,
                ScaleForms = definition.ScaleForms,
                GeneratedScaleForms = definition.GeneratedScaleForms,
                Suffixes = definition.Suffixes,
            };
        }

        /// <summary>Validates the fully inherited language model and reports all structural defects together.</summary>
        private static void ValidateResolvedLanguage(LanguageType language, string languageIdentifier)
        {
            var errors = new List<string>();
            void Require(bool condition, string path, string message)
            {
                if (!condition) errors.Add($"[{languageIdentifier}] {path}: {message}");
            }

            Require(language.Cultures?.Any(c => !string.IsNullOrWhiteSpace(c)) == true, "Cultures", "at least one non-empty culture is required.");
            Require(language.GroupSize > 0 && language.GroupSize < _decimalPowersOfTen.Length, "GroupSize", $"must be between 1 and {_decimalPowersOfTen.Length - 1}.");
            Require(!string.IsNullOrWhiteSpace(language.Zero), "Zero", "must be non-empty.");
            Require(!string.IsNullOrWhiteSpace(language.Minus) && language.Minus.Count(c => c == '*') == 1, "Minus", "must be non-empty and contain exactly one '*' body placeholder.");
            Require(language.Groups?.Groups != null && language.Groups.Groups.Count > 0, "Groups", "at least one group is required (a default <Groups> without onScale).");
            ValidateGroupTable(language.Groups, "Groups");
            foreach (var scoped in language.ScaleScopedGroups ?? [])
            {
                string path = $"Groups[onScale={scoped.OnScale}]";
                Require(scoped.Groups != null && scoped.Groups.Count > 0, path, "at least one group is required.");
                ValidateGroupTable(scoped, path);
            }
            Require(language.MultiplierPosition is null or "beforeScale" or "afterScale", "multiplierPosition", "must be 'beforeScale' or 'afterScale'.");
            // LexicalFormEntry is shared with the scale forms, the only forms whose forceVariants has a meaning (the
            // multiplier they govern); the XSD already rejects it elsewhere, this guards a programmatic model.
            foreach (var unit in language.TimeUnits?.Units ?? [])
                foreach (var form in unit?.Forms?.Entries ?? [])
                    Require(string.IsNullOrWhiteSpace(form?.ForceVariants), $"TimeUnits[{unit!.Name}].Forms[{form!.Key}].ForceVariants",
                        "forceVariants is only supported on the forms of a ScaleForm; a time unit forces variants with its own forceVariants.");

            void ValidateGroupTable(GroupsListType? table, string path)
            {
                if (table?.Groups == null) return;
                int expectedGroup = 1;
                foreach (var group in table.Groups.OrderBy(g => g.Level))
                {
                    int level = group.Level;
                    DigitListType digits = group;
                    Require(level == expectedGroup++, $"{path}[{level}]", "group levels must be contiguous starting at 1.");
                    Require(digits?.Digits != null, $"{path}[{level}].Digits", "digit list is required.");
                    if (digits?.Digits == null) continue;
                    var values = new HashSet<long>();
                    for (int i = 0; i < digits.Digits.Count; i++)
                    {
                        var digit = digits.Digits[i];
                        Require(digit != null, $"{path}[{level}].Digits[{i}]", "entry must not be null.");
                        if (digit == null) continue;
                        Require(values.Add(digit.Digit), $"{path}[{level}].Digits[{i}]", $"digit {digit.Digit} is duplicated.");
                        Require(digit.StringValue != null || digit.BuildString != null, $"{path}[{level}].Digits[{digit.Digit}]", "at least one of string or build must be non-null.");
                    }
                    for (int digit = 0; digit <= 9; digit++)
                        Require(values.Contains(digit), $"{path}[{level}].Digits[{digit}]", "required digit is missing.");
                }
            }

            if (language.TimeUnits?.Units != null)
            {
                var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (var unit in language.TimeUnits.Units)
                {
                    Require(unit != null, "TimeUnits", "unit entry must not be null.");
                    if (unit == null) continue;
                    Require(names.Add(unit.Name), $"TimeUnits[{unit.Name}]", "canonical name must be unique.");
                    Require(!string.IsNullOrWhiteSpace(unit.Singular), $"TimeUnits[{unit.Name}].Singular", "must be non-empty.");
                    Require(!string.IsNullOrWhiteSpace(unit.Plural), $"TimeUnits[{unit.Name}].Plural", "must be non-empty.");
                    Require(unit.Count1Form == null || !string.IsNullOrWhiteSpace(unit.Count1Form), $"TimeUnits[{unit.Name}].Count1Form", "must not be blank.");
                }
                foreach (string required in new[] { "hour", "minute", "second" })
                    Require(names.Contains(required), $"TimeUnits[{required}]", "canonical unit is required.");
            }

            if (language.DecimalDigitByDigitMaxDigits != null)
            {
                bool parsedLimit = int.TryParse(language.DecimalDigitByDigitMaxDigits, NumberStyles.Integer, CultureInfo.InvariantCulture, out int limit);
                Require(parsedLimit && limit >= 0, "DecimalDigitByDigitMaxDigits", "must be a non-negative integer.");
            }

            if (language.DecimalDigits?.DecimalDigits != null)
            {
                var decimalDigits = new HashSet<int>();
                foreach (var decimalDigit in language.DecimalDigits.DecimalDigits)
                {
                    Require(decimalDigit != null, "DecimalDigits", "entry must not be null.");
                    if (decimalDigit == null) continue;
                    Require(decimalDigit.Digit is >= 0 and <= 9, $"DecimalDigits[{decimalDigit.Digit}]", "digit must be between 0 and 9.");
                    Require(decimalDigits.Add(decimalDigit.Digit), $"DecimalDigits[{decimalDigit.Digit}]", "digit is duplicated.");
                    Require(!string.IsNullOrWhiteSpace(decimalDigit.StringValue), $"DecimalDigits[{decimalDigit.Digit}]", "string must be non-empty.");
                }
            }

            if (language.NumberScale == null)
            {
                bool parsed = BigInteger.TryParse(language.MaxNumber, NumberStyles.Integer, CultureInfo.InvariantCulture, out var maximum);
                Require(parsed, "MaxNumber", "is required when NumberScale is absent.");
                if (parsed && language.GroupSize > 0)
                {
                    // The units group is the first width of a group pattern, the uniform group size otherwise.
                    int[] pattern = [];
                    try { pattern = ParseGroupPattern(language.GroupPattern, languageIdentifier); }
                    catch (InvalidOperationException exception) { errors.Add(exception.Message); }
                    int unitsWidth = pattern.Length > 0 ? pattern[0] : language.GroupSize;
                    Require(maximum < BigInteger.Pow(10, unitsWidth), "MaxNumber", "must be below the first value requiring a scale name.");
                }
                language.NumberScale = new NumberScaleType
                {
                    StaticNames = new StaticNamesType
                    {
                        Scales = [new NumberType { Value = 0, StringValue = string.Empty }],
                    },
                };
            }
            else
            {
                Require(language.NumberScale.StaticNames?.Scales != null, "NumberScale.StaticNames", "static names are required (an empty list is allowed). ");
                if (language.NumberScale.StaticNames?.Scales != null)
                    foreach (var scaleName in language.NumberScale.StaticNames.Scales.Where(s => s.Value > 0))
                        Require(!string.IsNullOrWhiteSpace(scaleName.StringValue), $"NumberScale.StaticNames[{scaleName.Value}]", "scale names above index zero must be non-empty.");

                // Fusion is an intra-group composition primitive; prefix tables only contribute
                // their string values to generated scale names, so a Fusion there would be ignored.
                foreach (var (tableName, table) in new[]
                {
                    ("Scale0Prefixes", language.NumberScale.Scale0Prefixes),
                    ("UnitsPrefixes", language.NumberScale.UnitsPrefixes),
                    ("TensPrefixes", language.NumberScale.TensPrefixes),
                    ("HundredsPrefixes", language.NumberScale.HundredsPrefixes),
                })
                {
                    if (table?.Digits == null) continue;
                    foreach (var digit in table.Digits.Where(d => d?.Fusions is { Count: > 0 }))
                        Require(false, $"NumberScale.{tableName}[{digit.Digit}]", "Fusion is only valid on Groups digits.");
                }
            }

            if (errors.Count > 0)
                throw new InvalidOperationException("Resolved language configuration is invalid:" + Environment.NewLine + string.Join(Environment.NewLine, errors));
        }

        /// <summary>
        /// Parses the <c>groupPattern</c> attribute: comma-separated positive digit widths of the successive
        /// groups from the units upward, the last one repeating. The widths are checked against the digit
        /// tables by the converter itself.
        /// </summary>
        /// <param name="pattern">The attribute value, or <see langword="null"/> when absent.</param>
        /// <param name="languageIdentifier">The language identifier used in diagnostics.</param>
        /// <returns>The widths, or an empty array when the attribute is absent (uniform groups).</returns>
        /// <exception cref="InvalidOperationException">The attribute is blank or contains a non-positive or non-numeric width.</exception>
        internal static int[] ParseGroupPattern(string? pattern, string languageIdentifier)
        {
            if (pattern is null) return [];
            string[] parts = pattern.Split(',');
            var widths = new int[parts.Length];
            for (int i = 0; i < parts.Length; i++)
            {
                if (!int.TryParse(parts[i].Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out widths[i]) || widths[i] <= 0)
                    throw new InvalidOperationException(
                        $"[{languageIdentifier}] groupPattern \"{pattern}\": every width must be a positive integer (e.g. \"3,2\").");
            }
            return widths;
        }

        /// <summary>
        /// Returns the index of the group that holds the digit at <paramref name="digitIndex"/> (0 = units digit)
        /// for a group pattern, or for uniform groups of <paramref name="uniformWidth"/> digits when the
        /// pattern is empty.
        /// </summary>
        /// <param name="pattern">The group widths from the units upward, the last repeating; empty for uniform groups.</param>
        /// <param name="uniformWidth">The width of every group when <paramref name="pattern"/> is empty.</param>
        /// <param name="digitIndex">The 0-based position of the digit, from the units.</param>
        /// <returns>The 0-based group index (0 = units group).</returns>
        internal static int GroupIndexOfDigit(IReadOnlyList<int> pattern, int uniformWidth, int digitIndex)
        {
            if (pattern.Count == 0) return digitIndex / uniformWidth;
            int group = 0;
            int covered = pattern[0];
            while (digitIndex >= covered)
            {
                group++;
                covered += pattern[Math.Min(group, pattern.Count - 1)];
            }
            return group;
        }

        /// <summary>
        /// Validates that no two variant dimensions share a canonical name or alias (case-insensitive).
        /// </summary>
        private static void ValidateDimensionNames(
            IReadOnlyList<NumberToStringConverter.VariantDimension> dims, string languageIdentifier)
        {
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var d in dims)
            {
                if (!seen.Add(d.Name))
                    throw new InvalidOperationException(
                        $"[{languageIdentifier}] Duplicate variant dimension name '{d.Name}'.");
                if (!string.IsNullOrEmpty(d.LocalName) && !seen.Add(d.LocalName))
                    throw new InvalidOperationException(
                        $"[{languageIdentifier}] Variant dimension alias '{d.LocalName}' for '{d.Name}' " +
                        $"collides with an existing name or alias.");
            }
        }

        /// <summary>
        /// Validates that static scale entries have unique, zero-based, contiguous integer indices.
        /// </summary>
        private static void ValidateStaticScaleIndices(
            IReadOnlyList<NumberType> scales, string languageIdentifier)
        {
            var sorted = scales.OrderBy(s => s.Value).ToList();
            for (int i = 0; i < sorted.Count; i++)
            {
                if (sorted[i].Value != i)
                    throw new InvalidOperationException(
                        $"[{languageIdentifier}] Static scale indices must be unique and contiguous starting at 0. " +
                        $"Expected index {i} but found {sorted[i].Value}.");
            }
        }

        /// <summary>
        /// Builds a converter for a specific language definition and culture identifier.
        /// </summary>
        /// <param name="language">The language definition deserialized from XML.</param>
        /// <param name="languageIdentifier">The culture or language identifier currently bound to the converter.</param>
        /// <returns>A configured <see cref="NumberToStringConverter"/> instance.</returns>
        private static NumberToStringConverter ReadConverter(LanguageType language, string languageIdentifier)
        {
            // ValidateResolvedLanguage has already checked or completed these sections.
            var confScale = language.NumberScale!;
            var confStaticNames = confScale.StaticNames!;
            var confGroups = language.Groups!;

            ValidateStaticScaleIndices(confStaticNames.Scales, languageIdentifier);
            var scale = new NumberScale(
                confStaticNames.Scales.OrderBy(n => n.Value).Select(n => n.StringValue).ToArray(),
                confScale.Suffixes?.Values?.ToArray() ?? Array.Empty<string>(),
                confScale.StartIndex,
                confScale.VoidGroup,
                confScale.GroupSeparator,
                confScale.Scale0Prefixes?.Digits.OrderBy(n => n.Digit).Select(n => n.StringValue).ToArray(),
                confScale.UnitsPrefixes?.Digits.OrderBy(n => n.Digit).Select(n => n.StringValue).ToArray(),
                confScale.TensPrefixes?.Digits.OrderBy(n => n.Digit).Select(n => n.StringValue).ToArray(),
                confScale.HundredsPrefixes?.Digits.OrderBy(n => n.Digit).Select(n => n.StringValue).ToArray(),
                confScale.FirstLetterUpperCase
            )
            {
                SuffixSeparator = confScale.SuffixSeparator,
                MultiplierSeparator = confScale.MultiplierSeparator,
                // 0 (the public model's default) means no pairing; a negative value is rejected by NumberScale.
                PairedScalesFrom = confScale.PairedScalesFrom != 0 ? confScale.PairedScalesFrom : null,
            };

            var scaleFormEntries = confScale.ScaleForms ?? [];
            var duplicateScaleForm = scaleFormEntries.GroupBy(e => e.Scale).FirstOrDefault(g => g.Count() > 1);
            if (duplicateScaleForm != null)
                throw new ArgumentException(
                    $"[{languageIdentifier}] NumberScale declares more than one ScaleForm for scale {duplicateScaleForm.Key}.");

            var generatedScaleFormEntries = confScale.GeneratedScaleForms ?? [];
            var duplicateGeneratedForm = generatedScaleFormEntries.GroupBy(e => e.Suffix).FirstOrDefault(g => g.Count() > 1);
            if (duplicateGeneratedForm != null)
                throw new ArgumentException(
                    $"[{languageIdentifier}] NumberScale declares more than one GeneratedScaleForm for suffix {duplicateGeneratedForm.Key}.");

            BigInteger? configuredMaximum = string.IsNullOrWhiteSpace(language.MaxNumber)
                ? null
                : BigInteger.Parse(language.MaxNumber, CultureInfo.InvariantCulture);
            if (!scale.IsUnbounded)
            {
                if (!configuredMaximum.HasValue)
                    throw new InvalidOperationException($"[{languageIdentifier}] MaxNumber is required for a bounded NumberScale.");
                int maximumGroup = configuredMaximum.Value.IsZero
                    ? 0
                    : GroupIndexOfDigit(ParseGroupPattern(language.GroupPattern, languageIdentifier), language.GroupSize,
                        configuredMaximum.Value.ToString(CultureInfo.InvariantCulture).Length - 1);
                for (int groupIndex = 1; groupIndex <= maximumGroup; groupIndex++)
                    // The upper scale of a pair is read inside the multiplier of the named scale below it.
                    if (!scale.IsPairedUpperScale(groupIndex) && !scale.CanNameGroup(groupIndex))
                        throw new InvalidOperationException($"[{languageIdentifier}] NumberScale cannot name group {groupIndex} required by MaxNumber {configuredMaximum.Value}.");
            }

            IEnumerable<NumberToStringConverter.ReplacementRule> ParseReplacements(ReplacementsListType? list)
            {
                if (list?.Replacements == null) return [];
                var rules = new List<NumberToStringConverter.ReplacementRule>();
                foreach (var r in list.Replacements)
                {
                    if (r.NewValue != null)
                        rules.Add(new NumberToStringConverter.ReplacementRule(r.OldValue, r.NewValue, r.Scope, r.OnScale, r.OnValue));
                    else if (r.FormVariants == null || r.FormVariants.Count == 0)
                        throw new InvalidOperationException(
                            $"[{languageIdentifier}] Replacement for '{r.OldValue}' has neither a newValue " +
                            $"nor child form-variant elements. Either add newValue or provide at least one <Variant>.");
                    // else: no direct newValue but has form variants — handled by ExpandFormVariants in ParseVariantRules
                }
                return rules;
            }

            List<NumberToStringConverter.ReplacementRule> ParseOrdinalReplacements(List<ReplacementType>? list)
            {
                var rules = new List<NumberToStringConverter.ReplacementRule>();
                foreach (var r in list ?? [])
                {
                    if (r.NewValue == null)
                        throw new InvalidOperationException(
                            $"[{languageIdentifier}] Ordinal replacement for '{r.OldValue}' must declare a newValue; " +
                            "form-variant children are not supported in ordinal replacements.");
                    rules.Add(new NumberToStringConverter.ReplacementRule(r.OldValue, r.NewValue, r.Scope, r.OnScale, r.OnValue));
                }
                return rules;
            }

            List<CurrencyReplacementRule> ParseCurrencyReplacements(List<CurrencyReplacementType>? list)
            {
                var rules = new List<CurrencyReplacementRule>();
                foreach (var r in list ?? [])
                {
                    if (r.NewValue == null || r.FormVariants is { Count: > 0 })
                        throw new InvalidOperationException(
                            $"[{languageIdentifier}] Currency replacement for '{r.OldValue}' must declare a newValue; " +
                            "form-variant children are not supported in currency replacements.");
                    rules.Add(new CurrencyReplacementRule(
                        new NumberToStringConverter.ReplacementRule(r.OldValue, r.NewValue, r.Scope, r.OnScale, r.OnValue),
                        string.IsNullOrWhiteSpace(r.ExceptBeforeNoun) ? null : r.ExceptBeforeNoun.Split(',').Select(p => p.Trim())));
                }
                return rules;
            }

            ScaleConnectorRules? ParseScaleConnectorRules(ScaleConnectorType? element)
            {
                if (element is null) return null;
                var substitutions = new List<ScaleConnectorRule>();
                foreach (var s in element.Substitutions ?? [])
                {
                    string where = $"[{languageIdentifier}] ScaleConnector substitution '{s.Value}'";
                    substitutions.Add(new ScaleConnectorRule(
                        s.Value,
                        ParseConnectorRange(s.NumberRange, where, "numberRange"),
                        s.NumberModulo == 0 ? null : s.NumberModulo,
                        ParseConnectorRange(s.Scales, where, "scales")));
                }
                return new ScaleConnectorRules(element.Default ?? "", substitutions);
            }

            CurrencyNounConnector? ParseCurrencyNounConnector(CurrencyNounConnectorType? element)
            {
                if (element is null) return null;
                var substitutions = new List<CurrencyNounConnectorRule>();
                foreach (var s in element.Substitutions ?? [])
                {
                    string where = $"[{languageIdentifier}] Currency NounConnector substitution '{s.Value}'";
                    substitutions.Add(new CurrencyNounConnectorRule(
                        s.Value,
                        s.NounSeparator,
                        ParseConnectorRange(s.TerminalScales, where, "terminalScales"),
                        ParseConnectorRange(s.NumberRange, where, "numberRange"),
                        s.NumberModulo == 0 ? null : s.NumberModulo,
                        string.IsNullOrWhiteSpace(s.BeforeNoun) ? null : s.BeforeNoun.Split(',').Select(p => p.Trim())));
                }
                return new CurrencyNounConnector(element.Default ?? "", element.NounSeparator, substitutions);
            }

            static IntRange<long>? ParseConnectorRange(string? expression, string where, string attribute)
            {
                if (expression is null) return null;
                try
                {
                    return NumberToStringConverter.ParseRangeExpression(expression);
                }
                catch (Exception exception) when (exception is FormatException or OverflowException or ArgumentException or InvalidOperationException)
                {
                    throw new ArgumentException($"{where}: {attribute}=\"{expression}\" cannot be parsed ({exception.Message}).", attribute, exception);
                }
            }

            static IReadOnlyList<NumberToStringConverter.VariantDimension> ParseVariantDimensions(VariantsType? variants) =>
                variants?.Dimensions?
                    .Select(d => new NumberToStringConverter.VariantDimension(
                        d.Name,
                        d.ValuesRaw?.Split(',').Select(v => v.Trim()).Where(v => v.Length > 0).ToList()
                            ?? new List<string>(),
                        string.IsNullOrWhiteSpace(d.LocalName) ? null : d.LocalName.Trim()))
                    .ToList()
                ?? new List<NumberToStringConverter.VariantDimension>();

            // Build a normalizer that maps both canonical name and localName to the canonical name.
            // Used when loading variant constraints from XML attributes so that <Variant genus="…">
            // and <Variant gender="…"> are treated identically after German was renamed.
            var parsedDimensions = ParseVariantDimensions(language.Variants);
            ValidateDimensionNames(parsedDimensions, languageIdentifier);
            var nameNormalizer = parsedDimensions
                .SelectMany(d => string.IsNullOrEmpty(d.LocalName)
                    ? (IEnumerable<(string, string)>)[(d.Name, d.Name)]
                    : [(d.Name, d.Name), (d.LocalName, d.Name)])
                .ToDictionary(t => t.Item1, t => t.Item2, StringComparer.OrdinalIgnoreCase);

            string NormalizeDimName(string raw) =>
                nameNormalizer.TryGetValue(raw, out var canonical) ? canonical : raw;

            IReadOnlyList<NumberToStringConverter.VariantRule> ParseVariantRules(VariantsType? variants)
            {
                var result = new List<NumberToStringConverter.VariantRule>();

                if (variants?.Variants?.Count > 0)
                {
                    foreach (var variant in variants.Variants)
                        CollectVariantRules(variant, new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase), result);
                }

                // Expand form-variant replacements into synthetic VariantRule entries.
                // Multiple <Replacement> elements that share a constraint set are merged so that
                // one VariantRule entry holds all replacement rules for that combination.
                var syntheticByKey =
                    new Dictionary<string, (Dictionary<string, string> Constraints,
                                            List<NumberToStringConverter.ReplacementRule> Replacements,
                                            int Priority)>(StringComparer.Ordinal);

                foreach (var repl in language.Replacements?.Replacements ?? [])
                {
                    if (repl.FormVariants?.Count > 0)
                    {
                        foreach (var (c, form, priority) in ExpandFormVariants(repl.FormVariants, parsedDimensions,
                            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)))
                        {
                            var key = RankedConstraintKey(c, priority);
                            if (!syntheticByKey.TryGetValue(key, out var entry))
                            {
                                entry = (c, [], priority);
                                syntheticByKey[key] = entry;
                            }
                            entry.Replacements.Add(new NumberToStringConverter.ReplacementRule(repl.OldValue, form, repl.Scope, repl.OnScale,
                                repl.OnValue));
                        }
                    }
                }

                foreach (var (constraints, replacements, priority) in syntheticByKey.Values)
                    result.Add(new NumberToStringConverter.VariantRule(constraints, replacements, priority));

                return result;
            }

            void CollectVariantRules(
                VariantType variant,
                Dictionary<string, string> inheritedConstraints,
                List<NumberToStringConverter.VariantRule> result)
            {
                string? dimType = string.IsNullOrEmpty(variant.DimensionType)
                    ? null : NormalizeDimName(variant.DimensionType);

                if (dimType != null && string.IsNullOrEmpty(variant.VariantValue) && string.IsNullOrEmpty(variant.VariantValues))
                    throw new InvalidOperationException(
                        $"Variant with type=\"{variant.DimensionType}\" must declare either a \"variant\" or a \"values\" attribute.");

                // values="a,b,c" expands to one rule per value; variant="x" is the single-value form.
                IEnumerable<string> dimValues =
                    !string.IsNullOrEmpty(variant.VariantValues)
                        ? variant.VariantValues.Split(',').Select(v => v.Trim()).Where(v => v.Length > 0)
                        : !string.IsNullOrEmpty(variant.VariantValue)
                            ? [variant.VariantValue]
                            : [""];

                var replacements = new List<NumberToStringConverter.ReplacementRule>();
                foreach (var r in variant.Replacements ?? [])
                {
                    if (r.NewValue != null)
                        replacements.Add(new NumberToStringConverter.ReplacementRule(r.OldValue, r.NewValue, r.Scope, r.OnScale, r.OnValue));
                    else if (r.FormVariants == null || r.FormVariants.Count == 0)
                        throw new InvalidOperationException(
                            $"[{languageIdentifier}] Replacement for '{r.OldValue}' inside a Variant rule has neither " +
                            $"a newValue nor child form-variant elements.");
                    else
                        throw new InvalidOperationException(
                            $"[{languageIdentifier}] Replacement for '{r.OldValue}' inside a Variant rule has form-variant " +
                            $"children, which are not supported at this nesting level. Use a flat Variant element instead.");
                }

                foreach (var dimValue in dimValues)
                {
                    var constraints = new Dictionary<string, string>(inheritedConstraints, StringComparer.OrdinalIgnoreCase);
                    if (dimType != null && dimValue.Length > 0)
                        constraints[dimType] = dimValue;

                    result.Add(new NumberToStringConverter.VariantRule(constraints, replacements, variant.Priority));

                    foreach (var child in variant.NestedVariants ?? [])
                        CollectVariantRules(child, constraints, result);
                }
            }

            // Returns a stable string key for a constraint dictionary, used to merge form-variant
            // rules that share the same (dimension-type, dimension-value) combination.
            static string ConstraintKey(IReadOnlyDictionary<string, string> c) =>
                string.Join("|", c.OrderBy(kvp => kvp.Key, StringComparer.OrdinalIgnoreCase)
                                   .Select(kvp => $"{kvp.Key}={kvp.Value}"));

            // Keeps candidates with identical constraints but distinct explicit priorities separate.
            static string RankedConstraintKey(IReadOnlyDictionary<string, string> constraints, int priority) =>
                $"{ConstraintKey(constraints)}|priority={priority.ToString(CultureInfo.InvariantCulture)}";

            // Walks a FormVariantType tree and yields (constraints, form) pairs.
            // Intermediate nodes (variant attribute present, children present) add one constraint
            // and recurse; leaf nodes (forms attribute present) expand positional entries using the
            // matching Dimension declaration order.
            IEnumerable<(Dictionary<string, string> Constraints, string Form, int Priority)> ExpandFormVariants(
                IEnumerable<FormVariantType> nodes,
                IReadOnlyList<NumberToStringConverter.VariantDimension> dims,
                IReadOnlyDictionary<string, string> inherited)
            {
                foreach (var node in nodes)
                {
                    var constraints = new Dictionary<string, string>(inherited, StringComparer.OrdinalIgnoreCase);
                    if (!string.IsNullOrEmpty(node.DimensionType) && !string.IsNullOrEmpty(node.VariantValue))
                        constraints[NormalizeDimName(node.DimensionType)] = node.VariantValue;

                    if (!string.IsNullOrEmpty(node.Value))
                    {
                        // Single-value shorthand: variant="X" value="form" — yields exactly one (constraints, form) pair.
                        yield return (constraints, node.Value, node.Priority);
                    }
                    else if (!string.IsNullOrEmpty(node.Forms) && !string.IsNullOrEmpty(node.DimensionType))
                    {
                        var dimName = NormalizeDimName(node.DimensionType);
                        var dimValues = dims
                            .FirstOrDefault(d =>
                                string.Equals(d.Name, dimName, StringComparison.OrdinalIgnoreCase) ||
                                string.Equals(d.LocalName, dimName, StringComparison.OrdinalIgnoreCase))
                            ?.Values ?? (IReadOnlyList<string>)[];

                        var entries = node.Forms.Split(',');
                        if (entries.Length != dimValues.Count)
                            throw new InvalidOperationException(
                                $"Dimension '{dimName}' declares {dimValues.Count} value(s) " +
                                $"({string.Join(", ", dimValues)}) but forms=\"{node.Forms}\" " +
                                $"supplies {entries.Length} entry/entries. " +
                                $"The number of comma-separated forms must match the number of declared dimension values.");
                        for (int i = 0; i < dimValues.Count; i++)
                        {
                            var form = entries[i].Trim();
                            if (string.IsNullOrEmpty(form))
                                throw new InvalidOperationException(
                                    $"Dimension '{dimName}' value '{dimValues[i]}' (index {i}) has an empty form " +
                                    $"in forms=\"{node.Forms}\". All entries must be non-empty; " +
                                    $"use a named Variant element for partial mappings.");
                            var leafConstraints = new Dictionary<string, string>(constraints, StringComparer.OrdinalIgnoreCase)
                                { [dimName] = dimValues[i] };
                            yield return (leafConstraints, form, node.Priority);
                        }
                    }
                    else
                    {
                        foreach (var pair in ExpandFormVariants(node.NestedVariants ?? [], dims, constraints))
                            yield return pair;
                    }
                }
            }

            IReadOnlyList<NumberToStringConverter.OrdinalVariantRule> ParseOrdinalVariants(OrdinalsType? ordinals)
            {
                var result = new List<NumberToStringConverter.OrdinalVariantRule>();

                // --- Structural OrdinalVariants container (suffix/removeTrailing/word-rule overrides) ---
                var container = ordinals?.OrdinalVariantsContainer;
                if (container?.Variants?.Count > 0)
                {
                    foreach (var variant in container.Variants)
                        CollectOrdinalVariants(variant, new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase), result);
                }

                // --- Form-variant expansion from OrdinalException and Ordinal elements ---
                // Multiple elements can contribute to the same constraint set (e.g. an exception for
                // value 1 and a word rule for "один" both needing {gender=feminin, case=acc} = "первую").
                // We merge them into a single OrdinalVariantRule per constraint key so that
                // FindBestOrdinalVariant returns one rule containing both the exception dict and the
                // word-rule dict for that combination — preventing priority collisions at runtime.
                var syntheticByKey =
                    new Dictionary<string, (Dictionary<string, string> Constraints,
                                            Dictionary<long, string> Exceptions,
                                            Dictionary<string, string> WordRules,
                                            int Priority)>(StringComparer.Ordinal);

                (Dictionary<string, string> c, Dictionary<long, string> e, Dictionary<string, string> w, int p)
                    GetOrAddSynthetic(string key, Dictionary<string, string> constraints, int priority)
                {
                    if (!syntheticByKey.TryGetValue(key, out var entry))
                    {
                        entry = (constraints, new Dictionary<long, string>(), new Dictionary<string, string>(), priority);
                        syntheticByKey[key] = entry;
                    }
                    return entry;
                }

                // Default variant query: first declared value per dimension.
                // Used to select the no-variant fallback form when an ordinal element supplies
                // only FormVariants and omits the explicit string=/to= attribute.
                // Resolving by declared default rather than by expansion order makes the fallback
                // deterministic regardless of how <Variant> children are sequenced in the XML.
                var defaultVariantQuery = parsedDimensions
                    .Where(d => d.Values.Count > 0)
                    .ToDictionary(d => d.Name, d => d.Values[0], StringComparer.OrdinalIgnoreCase);

                bool MatchesDefaultQuery(IReadOnlyDictionary<string, string> constraints)
                {
                    if (constraints.Count != defaultVariantQuery.Count)
                        return false;
                    return defaultVariantQuery.All(kv =>
                        constraints.TryGetValue(kv.Key, out var actual) &&
                        string.Equals(actual, kv.Value, StringComparison.OrdinalIgnoreCase));
                }

                string SelectDefaultForm(IReadOnlyList<VariantTextCandidate> candidates, string context)
                {
                    VariantTextCandidate? selected = VariantRulePrecedence.SelectBestUnique(
                        candidates,
                        candidate => candidate.Constraints,
                        candidate => candidate.Priority,
                        defaultVariantQuery,
                        context);
                    return selected?.Text ?? throw new InvalidOperationException(
                        $"[{languageIdentifier}] {context} has no form matching the declared default variant values.");
                }

                var fallbackExceptions = new Dictionary<long, string>();
                var fallbackWordRules  = new Dictionary<string, string>();

                foreach (var exc in ordinals?.Exceptions ?? [])
                {
                    if (exc.FormVariants?.Count > 0)
                    {
                        bool needsDefault = exc.StringValue == null;
                        var defaultCandidates = new List<VariantTextCandidate>();

                        foreach (var (c, form, priority) in ExpandFormVariants(exc.FormVariants, parsedDimensions,
                            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)))
                        {
                            if (needsDefault && MatchesDefaultQuery(c))
                                defaultCandidates.Add(new VariantTextCandidate(c, form, priority));
                            var entry = GetOrAddSynthetic(RankedConstraintKey(c, priority), c, priority);
                            entry.e[exc.Value] = form;
                        }

                        if (needsDefault)
                        {
                            string defaultForm = SelectDefaultForm(
                                defaultCandidates, $"OrdinalException[{exc.Value}].DefaultForm");
                            fallbackExceptions.TryAdd(exc.Value, defaultForm);
                        }
                    }
                }

                foreach (var rule in ordinals?.Rules ?? [])
                {
                    if (rule.FormVariants?.Count > 0)
                    {
                        bool needsDefault = rule.To == null;
                        var defaultCandidates = new List<VariantTextCandidate>();

                        foreach (var (c, form, priority) in ExpandFormVariants(rule.FormVariants, parsedDimensions,
                            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)))
                        {
                            if (needsDefault && MatchesDefaultQuery(c))
                                defaultCandidates.Add(new VariantTextCandidate(c, form, priority));
                            var entry = GetOrAddSynthetic(RankedConstraintKey(c, priority), c, priority);
                            entry.w[rule.From] = form;
                        }

                        if (needsDefault)
                        {
                            string defaultForm = SelectDefaultForm(
                                defaultCandidates, $"Ordinal[{rule.From}].DefaultForm");
                            fallbackWordRules.TryAdd(rule.From, defaultForm);
                        }
                    }
                }

                // Merge synthetic exceptions/wordRules into any container rule sharing the same
                // constraint key. Without this, a container rule (suffix=sten, exceptions={}) and
                // a synthetic rule (exceptions={1:"ersten",...}, suffix=null) both have specificity
                // 3 and FindBestOrdinalVariant picks whichever appears first, losing the other's data.
                var containerKeyToIndex = new Dictionary<string, int>(StringComparer.Ordinal);
                for (int i = 0; i < result.Count; i++)
                    containerKeyToIndex[RankedConstraintKey(result[i].Constraints, result[i].Priority)] = i;

                foreach (var (constraints, exceptions, wordRules, priority) in syntheticByKey.Values)
                {
                    var key = RankedConstraintKey(constraints, priority);
                    if (containerKeyToIndex.TryGetValue(key, out var idx))
                    {
                        var existing = result[idx];
                        var mergedExc = new Dictionary<long, string>(existing.Exceptions);
                        foreach (var kv in exceptions) mergedExc[kv.Key] = kv.Value;
                        var mergedWr = new Dictionary<string, string>(existing.WordRules);
                        foreach (var kv in wordRules) mergedWr[kv.Key] = kv.Value;
                        result[idx] = new NumberToStringConverter.OrdinalVariantRule(
                            existing.Constraints, mergedExc, mergedWr,
                            existing.Suffix, existing.RemoveTrailing, existing.Replacements, existing.Priority);
                    }
                    else
                    {
                        result.Add(new NumberToStringConverter.OrdinalVariantRule(constraints, exceptions, wordRules, null, null, priority));
                    }
                }

                if (fallbackExceptions.Count > 0 || fallbackWordRules.Count > 0)
                    result.Add(new NumberToStringConverter.OrdinalVariantRule(
                        new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase),
                        fallbackExceptions, fallbackWordRules, null, null));

                return result;
            }

            void CollectOrdinalVariants(
                OrdinalVariantElementType variant,
                Dictionary<string, string> inheritedConstraints,
                List<NumberToStringConverter.OrdinalVariantRule> result)
            {
                string? dimType = string.IsNullOrEmpty(variant.DimensionType)
                    ? null : NormalizeDimName(variant.DimensionType);

                if (dimType != null && string.IsNullOrEmpty(variant.VariantValue) && string.IsNullOrEmpty(variant.VariantValues))
                    throw new InvalidOperationException(
                        $"OrdinalVariant with type=\"{variant.DimensionType}\" must declare either a \"variant\" or a \"values\" attribute.");

                // values="a,b,c" expands to one rule per value; variant="x" is the single-value form.
                IEnumerable<string> dimValues =
                    !string.IsNullOrEmpty(variant.VariantValues)
                        ? variant.VariantValues.Split(',').Select(v => v.Trim()).Where(v => v.Length > 0)
                        : !string.IsNullOrEmpty(variant.VariantValue)
                            ? [variant.VariantValue]
                            : [""];

                var exceptions = variant.Exceptions?.Where(e => e.StringValue != null)
                    .ToDictionary(e => e.Value, e => e.StringValue!)
                    ?? new Dictionary<long, string>();
                var wordRules = variant.Rules?.Where(r => r.To != null)
                    .ToDictionary(r => r.From, r => r.To!)
                    ?? new Dictionary<string, string>();
                var replacements = ParseOrdinalReplacements(variant.Replacements);

                foreach (var dimValue in dimValues)
                {
                    var constraints = new Dictionary<string, string>(inheritedConstraints, StringComparer.OrdinalIgnoreCase);
                    if (dimType != null && dimValue.Length > 0)
                        constraints[dimType] = dimValue;

                    result.Add(new NumberToStringConverter.OrdinalVariantRule(
                        constraints, exceptions, wordRules, variant.Suffix, variant.RemoveTrailing, replacements, variant.Priority));

                    foreach (var child in variant.NestedVariants ?? [])
                        CollectOrdinalVariants(child, constraints, result);
                }
            }

            // Parses "group(0,1,-1)" → (Group, [0,1,-1]), "end" → (End, null), etc.
            static (NumberToStringConverter.TriggerAt At, int[]? Indices) ParseExecuteAt(string raw)
            {
                if (string.IsNullOrWhiteSpace(raw)) return (NumberToStringConverter.TriggerAt.End, null);
                raw = raw.Trim();
                int parenIdx = raw.IndexOf('(');
                string core = parenIdx >= 0 ? raw[..parenIdx].Trim() : raw;
                string? indexPart = parenIdx >= 0 ? raw[(parenIdx + 1)..].TrimEnd(')').Trim() : null;

                var at = core.ToLowerInvariant() switch
                {
                    "group"          => NumberToStringConverter.TriggerAt.Group,
                    "groupwithscale" => NumberToStringConverter.TriggerAt.GroupWithScale,
                    _                => NumberToStringConverter.TriggerAt.End,
                };

                int[]? indices = null;
                if (indexPart != null)
                {
                    indices = indexPart.Split(',')
                        .Select(s => s.Trim()).Where(s => s.Length > 0)
                        .Select(s => int.Parse(s, System.Globalization.CultureInfo.InvariantCulture))
                        .ToArray();
                    if (indices.Length == 0) indices = null;
                }
                return (at, indices);
            }

            IReadOnlyList<NumberToStringConverter.TriggerRule> ParseTriggers(List<TriggerType>? triggers)
            {
                if (triggers == null || triggers.Count == 0) return [];

                var result = new List<NumberToStringConverter.TriggerRule>();
                foreach (var trigger in triggers)
                {
                    var (at, indices) = ParseExecuteAt(trigger.ExecuteAt);
                    var replaces = new List<NumberToStringConverter.TriggerReplace>();

                    foreach (var replace in trigger.Replaces ?? [])
                    {
                        string? defaultTo = replace.To;
                        var forms = new List<NumberToStringConverter.TriggerReplacementForm>();

                        if (replace.FormVariants?.Count > 0)
                        {
                            foreach (var (constraints, form, priority) in ExpandFormVariants(
                                replace.FormVariants, parsedDimensions,
                                new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)))
                            {
                                forms.Add(new NumberToStringConverter.TriggerReplacementForm(constraints, form, priority));
                            }
                        }

                        replaces.Add(new NumberToStringConverter.TriggerReplace(
                            replace.From, replace.IsRegex, forms, defaultTo));
                    }

                    result.Add(new NumberToStringConverter.TriggerRule(at, indices, replaces));
                }
                return result;
            }

            var options = new NumberToStringConverterOptions
            {
                Group = language.GroupSize,
                GroupPattern = ParseGroupPattern(language.GroupPattern, languageIdentifier),
                Separator = language.Separator ?? " ",
                GroupSeparator = language.GroupSeparator ?? "",
                Zero = language.Zero,
                Minus = language.Minus,
                DecimalSeparator = language.DecimalSeparator ?? ",",
                Groups = confGroups.Groups.ToDictionary(g => g.Level, g => (DigitListType)g),
                ScaleScopedGroups = (language.ScaleScopedGroups ?? [])
                    .Select(g => new ScaleScopedGroups(g.OnScale!, g.Groups.ToDictionary(group => group.Level, group => (DigitListType)group)))
                    .ToList(),
                ScaleMultiplierPosition = language.MultiplierPosition == "afterScale"
                    ? ScaleMultiplierPosition.AfterScale
                    : ScaleMultiplierPosition.BeforeScale,
                Exceptions = language.Exceptions?.Numbers?.ToDictionary(e => (long)e.Value, e => e.StringValue)
                    ?? new Dictionary<long, string>(),
                Replacements = ParseReplacements(language.Replacements),
                Scale = scale,
                LanguageSpecifics = ResolveLanguageSpecifics(language.LanguageSpecificsTypeName),
                LanguageIdentifier = languageIdentifier,
                Fractions = language.Fractions?.Fractions?.ToDictionary(f => f.Digits, f => f.StringValue)
                    ?? new Dictionary<int, string>(),
                FractionForcedVariants = language.Fractions?.Fractions?
                    .Where(f => !string.IsNullOrWhiteSpace(f.ForceVariants))
                    .ToDictionary(f => f.Digits, f => ForcedVariantSet.Parse(f.ForceVariants, languageIdentifier, $"Fractions[{f.Digits}]")),
                MaxNumber = string.IsNullOrWhiteSpace(language.MaxNumber)
                    ? null
                    : BigInteger.Parse(language.MaxNumber, CultureInfo.InvariantCulture),
                FractionSeparator = language.FractionSeparator,
                DecimalDigitByDigitMaxDigits = string.IsNullOrWhiteSpace(language.DecimalDigitByDigitMaxDigits)
                    ? null
                    : int.Parse(language.DecimalDigitByDigitMaxDigits, NumberStyles.Integer, CultureInfo.InvariantCulture),
                MixedFractionSeparator = string.IsNullOrWhiteSpace(language.MixedFractionSeparator)
                    ? null
                    : language.MixedFractionSeparator,
                DecimalDigitForms = language.DecimalDigits?.DecimalDigits?.ToDictionary(d => d.Digit, d => d.StringValue)
                    ?? new Dictionary<int, string>(),
                OrdinalSuffix = language.Ordinals?.Suffix,
                OrdinalRemoveTrailing = language.Ordinals?.RemoveTrailing,
                OrdinalExceptions = language.Ordinals?.Exceptions?
                    .Where(e => e.StringValue != null)
                    .ToDictionary(e => e.Value, e => e.StringValue!)
                    ?? new Dictionary<long, string>(),
                OrdinalWordRules = language.Ordinals?.Rules?
                    .Where(r => r.To != null)
                    .ToDictionary(r => r.From, r => r.To!)
                    ?? new Dictionary<string, string>(),
                OrdinalStemRules = language.Ordinals?.Stems?
                    .Select(s => new OrdinalStemRule(s.From!, s.To!))
                    .ToList()
                    ?? [],
                OrdinalReplacements = ParseOrdinalReplacements(language.Ordinals?.Replacements),
                OrdinalScaleRules = language.Ordinals?.ScaleRules?
                    .Select(s => new OrdinalScaleRule(s.Scales!, s.MultiplierSeparator!))
                    .ToList()
                    ?? [],
                OrdinalCompositionRules = language.Ordinals?.CompositionRules?
                    .Select(c => new OrdinalCompositionRule(c.For!, c.Divisor, c.Separator!))
                    .ToList()
                    ?? [],
                OrdinalPrefix = language.Ordinals?.Prefix,
                OrdinalVariants = ParseOrdinalVariants(language.Ordinals),
                VariantDimensions = parsedDimensions,
                VariantRules = ParseVariantRules(language.Variants),
                Triggers = ParseTriggers(language.Triggers),
                YearFormat = language.YearFormat == null ? null : new YearFormatOptions(
                    language.YearFormat.HundredWord,
                    language.YearFormat.ZeroConnector,
                    language.YearFormat.SplitRanges.Count == 0 ? null
                        : new IntRange<int>(string.Join(",", language.YearFormat.SplitRanges.Select(r => $"{r.From}-{r.To}"))),
                    language.YearFormat.BeforeChristSuffix),
                Multiplicatives = language.Multiplicatives?.Entries
                    ?.ToDictionary(e => e.Value, e => e.String),
                MultiplicativeSuffix = language.Multiplicatives?.Suffix,
                GroupConnector = language.GroupConnector,
                GroupConnectorThreshold = language.GroupConnectorThreshold,
                IntraGroupConnector = language.IntraGroupConnector,
                IntraGroupConnectorThreshold = language.IntraGroupConnectorThreshold,
                ScaleConnector = language.ScaleConnector,
                ScaleConnectorThreshold = language.ScaleConnectorThreshold,
                ScaleConnectorRules = ParseScaleConnectorRules(language.ScaleConnectorRules),
                FinalComponentConnector = string.IsNullOrWhiteSpace(language.FinalComponentConnector)
                    ? null
                    : language.FinalComponentConnector,
                FinalGroupConnector = string.IsNullOrWhiteSpace(language.FinalGroupConnector)
                    ? null
                    : language.FinalGroupConnector,
                InternalZeroGroupString = string.IsNullOrWhiteSpace(language.InternalZeroGroupString)
                    ? null
                    : language.InternalZeroGroupString,
                // Parsed here, validated and canonicalized against the language by the converter.
                CurrencyForcedVariants = string.IsNullOrWhiteSpace(language.Currency?.ForceVariants)
                    ? null
                    : ForcedVariantSet.Parse(language.Currency!.ForceVariants, languageIdentifier, "Currency"),
                CurrencyTerminalScaleConnector = string.IsNullOrWhiteSpace(language.Currency?.TerminalScaleConnector)
                    ? null
                    : language.Currency!.TerminalScaleConnector,
                CurrencyTerminalScales = string.IsNullOrWhiteSpace(language.Currency?.TerminalScales)
                    ? null
                    : language.Currency!.TerminalScales,
                CurrencyNounConnector = ParseCurrencyNounConnector(language.Currency?.NounConnector),
                CurrencyReplacements = ParseCurrencyReplacements(language.Currency?.Replacements),
                // Every <ScaleForm> registers its scale (with empty forms when it only names a
                // selector) so that its index is validated; selectors are resolved here, once.
                ScaleForms = scaleFormEntries.ToDictionary(
                    e => e.Scale,
                    e => e.Forms?.Entries is { Count: > 0 }
                        ? LexicalFormSet.Create(e.Forms.Entries.Select(f => (f.Key, f.Value)))
                        : LexicalFormSet.Empty),
                // Per form, like GeneratedScaleForm: the variants the selected form forces on its multiplier
                // (Spanish millón/millones: gender=masculino); validated against the language by the converter.
                ScaleFormMultiplierForcedVariants = scaleFormEntries
                    .Where(e => e.Forms?.Entries?.Any(f => !string.IsNullOrWhiteSpace(f.ForceVariants)) == true)
                    .ToDictionary(
                        e => e.Scale,
                        e => (IReadOnlyDictionary<string, ForcedVariantSet>)e.Forms!.Entries!
                            .Where(f => !string.IsNullOrWhiteSpace(f.ForceVariants))
                            .ToDictionary(f => f.Key, f => ForcedVariantSet.Parse(f.ForceVariants, languageIdentifier,
                                $"ScaleForms[{e.Scale}].{f.Key}"), StringComparer.OrdinalIgnoreCase)),
                ScaleFormSelectors = scaleFormEntries
                    .Where(e => !string.IsNullOrWhiteSpace(e.LexicalFormSelector?.Type) || !string.IsNullOrWhiteSpace(e.FormSelector))
                    .ToDictionary(e => e.Scale, e => ResolveLexicalFormSelector(
                        !string.IsNullOrWhiteSpace(e.LexicalFormSelector?.Type) ? e.LexicalFormSelector!.Type : e.FormSelector,
                        languageIdentifier,
                        XmlElementToXElement(e.LexicalFormSelector?.Configuration))),
                // An absent attribute is null (the NumberScale default applies); an explicit "" is kept.
                ScaleFormMultiplierSeparators = scaleFormEntries
                    .Where(e => e.MultiplierSeparator != null)
                    .ToDictionary(e => e.Scale, e => e.MultiplierSeparator!),
                // Selectors are resolved here, once; forced variants are parsed here and validated
                // against the language by the converter.
                GeneratedScaleForms = generatedScaleFormEntries.ToDictionary(
                    e => e.Suffix,
                    e => new GeneratedScaleForm(
                        LexicalFormSet.Create((e.Forms?.Entries ?? []).Select(f => (f.Key, f.Value))),
                        !string.IsNullOrWhiteSpace(e.LexicalFormSelector?.Type) || !string.IsNullOrWhiteSpace(e.FormSelector)
                            ? ResolveLexicalFormSelector(
                                !string.IsNullOrWhiteSpace(e.LexicalFormSelector?.Type) ? e.LexicalFormSelector!.Type : e.FormSelector,
                                languageIdentifier,
                                XmlElementToXElement(e.LexicalFormSelector?.Configuration))
                            : null,
                        (e.Forms?.Entries ?? [])
                            .Where(f => !string.IsNullOrWhiteSpace(f.ForceVariants))
                            .ToDictionary(f => f.Key, f => ForcedVariantSet.Parse(f.ForceVariants, languageIdentifier,
                                $"GeneratedScaleForms[{e.Suffix}].{f.Key}"), StringComparer.OrdinalIgnoreCase))),
                TimeUnits = language.TimeUnits?.Units?
                    .ToDictionary(u => u.Name, u => (u.Singular, u.Plural, u.Count1Form)),
                TimeUnitForcedVariants = language.TimeUnits?.Units?
                    .Where(u => !string.IsNullOrWhiteSpace(u.ForceVariants))
                    .ToDictionary(u => u.Name, u => ForcedVariantSet.Parse(u.ForceVariants, languageIdentifier, $"TimeUnits[{u.Name}]")),
                TimeUnitForms = language.TimeUnits?.Units?
                    .Where(u => u.Forms?.Entries is { Count: > 0 })
                    .ToDictionary(u => u.Name, u => LexicalFormSet.Create(u.Forms!.Entries!.Select(f => (f.Key, f.Value)))),
                TimeUnitFormSelectors = language.TimeUnits?.Units?
                    .Where(u => !string.IsNullOrWhiteSpace(u.LexicalFormSelector?.Type) || !string.IsNullOrWhiteSpace(u.FormSelector))
                    .ToDictionary(u => u.Name, u => ResolveLexicalFormSelector(
                        !string.IsNullOrWhiteSpace(u.LexicalFormSelector?.Type) ? u.LexicalFormSelector!.Type : u.FormSelector,
                        languageIdentifier,
                        XmlElementToXElement(u.LexicalFormSelector?.Configuration))),
                SpecialHours = language.TimeUnits?.SpecialHours?
                    .Select(s => new SpecialHourRule(s.Hour, s.Value, s.WholeHour))
                    .ToList() ?? [],
                ClockTime = language.ClockTime == null ? null : new ClockTimeFormatOptions
                {
                    Step = language.ClockTime.Step,
                    HourCycle = language.ClockTime.HourCycle,
                    Rules = language.ClockTime.Rules?.Select(r => new ClockTimeRule(
                        new IntRange<int>(r.Range),
                        r.HourOffset,
                        r.HourForm,
                        r.Pattern,
                        r.AmountReferenceSpecified ? r.AmountReference : null,
                        r.AmountDirectionSpecified ? r.AmountDirection : null)
                    {
                        SpecialHourPattern = r.SpecialHourPattern,
                        DisplayHourRange = string.IsNullOrWhiteSpace(r.DisplayHourRange)
                            ? null
                            : new IntRange<int>(r.DisplayHourRange),
                        HourForcedVariants = ForcedVariantSet.Parse(r.HourForceVariants, languageIdentifier, $"ClockTime[{r.Range}].HourForcedVariants"),
                        AmountForcedVariants = ForcedVariantSet.Parse(r.AmountForceVariants, languageIdentifier, $"ClockTime[{r.Range}].AmountForcedVariants"),
                    }).ToArray() ?? [],
                },
                DatePattern = language.DateFormat?.Pattern,
                DateFirstDay = language.DateFormat?.FirstDay,
                DateFirstCardinalDay = language.DateFormat?.FirstCardinalDay,
                DateTimeConnector = language.DateFormat?.DateTimeConnector,
            };

            var converter = new NumberToStringConverter(options);
            ValidateVariantReferences(converter, languageIdentifier);
            return converter;
        }

        /// <summary>
        /// Validates that all variant dimension references in VariantRules, OrdinalVariants, and
        /// TriggerReplace.Forms constraints are declared dimensions for the converter, and that
        /// the constraint values used are among the values declared for that dimension.
        /// Throws <see cref="InvalidOperationException"/> when an unknown dimension key or an
        /// undeclared value is found.
        /// </summary>
        private static void ValidateVariantReferences(NumberToStringConverter converter, string configSource)
        {
            var dimensionsByKey = converter.VariantDimensions
                .SelectMany(d => new[] { d.Name }.Concat(d.LocalName != null ? [d.LocalName] : [])
                    .Select(key => (key, dimension: d)))
                .ToDictionary(t => t.key, t => t.dimension, StringComparer.OrdinalIgnoreCase);

            string Declared() =>
                string.Join(", ", converter.VariantDimensions.Select(d => d.Name));

            void ValidateKeyValue(string kind, string key, string value)
            {
                if (!dimensionsByKey.TryGetValue(key, out var dimension))
                    throw new InvalidOperationException(
                        $"[{configSource}] {kind} references unknown dimension '{key}'. " +
                        $"Declared: [{Declared()}].");

                if (!dimension.Values.Contains(value, StringComparer.OrdinalIgnoreCase))
                    throw new InvalidOperationException(
                        $"[{configSource}] {kind} references unknown value '{value}' for dimension '{key}'. " +
                        $"Declared values: [{string.Join(", ", dimension.Values)}].");
            }

            foreach (var rule in converter.VariantRules)
                foreach (var (key, value) in rule.Constraints)
                    ValidateKeyValue("Variant rule", key, value);

            foreach (var rule in converter.OrdinalVariants)
                foreach (var (key, value) in rule.Constraints)
                    ValidateKeyValue("OrdinalVariant rule", key, value);

            foreach (var trigger in converter.Triggers)
            {
                foreach (var replace in trigger.Replaces)
                {
                    foreach (var form in replace.Forms)
                    {
                        foreach (var (key, value) in form.Constraints)
                            ValidateKeyValue("TriggerReplace", key, value);
                    }
                }
            }
        }

        /// <summary>
        /// Resolves a language-specific finalizer from a configured type name.
        /// Explicitly registered instances (via <see cref="RegisterLanguageSpecifics(string, INumberToStringLanguageSpecifics)"/>) take
        /// priority over the reflection-based lookup.
        /// </summary>
        /// <param name="typeName">The configured type name.</param>
        /// <returns>The resolved instance, or a no-op implementation when the type cannot be resolved.</returns>
        private static INumberToStringLanguageSpecifics ResolveLanguageSpecifics(string? typeName)
        {
            if (string.IsNullOrWhiteSpace(typeName))
            {
                return new DefaultNumberToStringLanguageSpecifics();
            }

            if (_registeredSpecifics.TryGetValue(typeName, out var registered))
            {
                try
                {
                    return registered() ?? throw new InvalidOperationException("The registered factory returned null.");
                }
                catch (Exception ex)
                {
                    throw new InvalidOperationException($"LanguageSpecifics factory for configured type '{typeName}' failed.", ex);
                }
            }

            Type? specificsType = Type.GetType(typeName, throwOnError: false);
            if (specificsType == null)
            {
                specificsType = AppDomain.CurrentDomain.GetAssemblies()
                    .SelectMany(a => SafeGetTypes(a))
                    .FirstOrDefault(t => string.Equals(t.FullName, typeName, StringComparison.Ordinal)
                                         || string.Equals(t.Name, typeName, StringComparison.Ordinal));
            }

            if (specificsType == null)
                throw new InvalidOperationException(
                    $"LanguageSpecifics type '{typeName}' could not be found in any loaded assembly. " +
                    $"Call RegisterLanguageSpecifics(\"{typeName}\", instance) before loading the configuration.");

            if (!typeof(INumberToStringLanguageSpecifics).IsAssignableFrom(specificsType)
                || specificsType.IsAbstract
                || specificsType.IsInterface)
                throw new InvalidOperationException(
                    $"LanguageSpecifics type '{typeName}' does not implement INumberToStringLanguageSpecifics " +
                    $"or is abstract/interface.");

            return Activator.CreateInstance(specificsType) as INumberToStringLanguageSpecifics
                   ?? throw new InvalidOperationException(
                       $"LanguageSpecifics type '{typeName}' could not be instantiated.");
        }

        /// <summary>
        /// Resolves a configured <c>formSelector</c>/<c>&lt;LexicalFormSelector&gt;</c> value to a
        /// ready-to-use <see cref="ILexicalFormSelector"/> instance via the shared
        /// <see cref="_lexicalFormSelectorActivators"/> registry: an explicit registration or the
        /// built-in <c>"default"</c> alias is an immediate cache hit; any other type name is
        /// resolved by reflection on first use (see <see cref="LoadLexicalFormSelectorActivator"/>)
        /// and reused afterwards, so <see cref="Type.GetType(string, bool)"/>, assembly scanning,
        /// and <see cref="Type.GetConstructor(Type[])"/> run at most once per distinct selector
        /// implementation, not once per configured unit that references it. The cached activator is
        /// then invoked, with each unit's own <paramref name="configuration"/>, for every use of the
        /// type name — so the same type resolved for two units with two different configurations
        /// still produces two independently-configured selector instances. Called at most once per
        /// configured unit, during configuration loading / converter construction — never from a
        /// conversion method.
        /// </summary>
        /// <param name="typeName">
        /// The configured type name, a built-in alias (currently only <c>"default"</c>), or
        /// <see langword="null"/>/blank for the default selector.
        /// </param>
        /// <param name="languageIdentifier">
        /// The owning language identifier, used only for diagnostics. Carried by the exception
        /// thrown for an activation failure (e.g. a selector constructor throwing for this specific
        /// unit's configuration); a type-discovery failure (type not found / wrong shape / no usable
        /// constructor) is raised from the shared, language-agnostic activator cache and therefore
        /// always carries a <see langword="null"/> <see cref="NumberToStringConfigurationException.LanguageIdentifier"/>.
        /// </param>
        /// <param name="configuration">
        /// The selector-owned <c>&lt;Configuration&gt;</c> subtree, or <see langword="null"/> when
        /// the unit supplied only a plain <c>formSelector</c> attribute (or none). Passed to the
        /// selector's <see cref="LexicalFormSelectorConfiguration"/> unread by the core library.
        /// </param>
        /// <returns>A ready-to-use selector instance.</returns>
        /// <exception cref="NumberToStringConfigurationException">
        /// The type could not be found in any loaded assembly, does not implement
        /// <see cref="ILexicalFormSelector"/> (or is abstract/interface), has no usable constructor,
        /// or could not be instantiated — error code <c>"UNTS008"</c>.
        /// </exception>
        internal static ILexicalFormSelector ResolveLexicalFormSelector(string? typeName, string? languageIdentifier, XElement? configuration = null)
        {
            if (string.IsNullOrWhiteSpace(typeName))
                return DefaultLexicalFormSelector.Instance;

            var config = new LexicalFormSelectorConfiguration(typeName, languageIdentifier, configuration);
            Func<LexicalFormSelectorConfiguration, ILexicalFormSelector> activator = _lexicalFormSelectorActivators[typeName];

            try
            {
                return activator(config)
                       ?? throw new InvalidOperationException("The resolved activator returned null.");
            }
            catch (Exception ex) when (ex is not NumberToStringConfigurationException)
            {
                throw new NumberToStringConfigurationException("UNTS008", languageIdentifier, typeName,
                    $"Lexical form selector type '{typeName}' could not be instantiated: {UnwrapMessage(ex)}");
            }
        }

        /// <summary>
        /// <see cref="CachedLoader{TKey, TValue}.TryLoadValueDelegate"/> backing
        /// <see cref="_lexicalFormSelectorActivators"/>: resolves an unregistered type name to a
        /// type once and returns a reusable activation delegate — the expensive part (type/
        /// constructor lookup) — without invoking it. Always returns <see langword="true"/>; a
        /// failure to resolve is a deterministic <see cref="NumberToStringConfigurationException"/>
        /// rather than a cache miss, so it is never itself cached (a later resolution attempt for
        /// the same type name retries reflection from scratch).
        /// </summary>
        /// <param name="typeName">The type name to resolve.</param>
        /// <param name="activator">The resolved, reusable activation delegate.</param>
        /// <exception cref="NumberToStringConfigurationException">
        /// The type could not be found, does not implement <see cref="ILexicalFormSelector"/> (or is
        /// abstract/interface), or declares no constructor this resolver can use — error code
        /// <c>"UNTS008"</c>, with a <see langword="null"/> <c>LanguageIdentifier</c> since this
        /// loader is shared across every language.
        /// </exception>
        private static bool LoadLexicalFormSelectorActivator(string typeName, out Func<LexicalFormSelectorConfiguration, ILexicalFormSelector> activator)
        {
            Type? selectorType = Type.GetType(typeName, throwOnError: false);
            selectorType ??= AppDomain.CurrentDomain.GetAssemblies()
                .SelectMany(SafeGetTypes)
                .FirstOrDefault(t => string.Equals(t.FullName, typeName, StringComparison.Ordinal)
                                     || string.Equals(t.Name, typeName, StringComparison.Ordinal));

            if (selectorType == null)
                throw new NumberToStringConfigurationException("UNTS008", null, typeName,
                    $"Lexical form selector type '{typeName}' could not be found in any loaded assembly. " +
                    $"Call RegisterLexicalFormSelector(\"{typeName}\", instance) before loading the configuration, " +
                    "or use the built-in \"default\" selector.");

            if (!typeof(ILexicalFormSelector).IsAssignableFrom(selectorType) || selectorType.IsAbstract || selectorType.IsInterface)
                throw new NumberToStringConfigurationException("UNTS008", null, typeName,
                    $"Lexical form selector type '{typeName}' does not implement ILexicalFormSelector or is abstract/interface.");

            var configConstructor = selectorType.GetConstructor([typeof(LexicalFormSelectorConfiguration)]);
            if (configConstructor != null)
            {
                activator = config => (ILexicalFormSelector)configConstructor.Invoke([config]);
                return true;
            }

            var parameterlessConstructor = selectorType.GetConstructor(Type.EmptyTypes);
            if (parameterlessConstructor != null)
            {
                activator = _ => (ILexicalFormSelector)parameterlessConstructor.Invoke(null);
                return true;
            }

            throw new NumberToStringConfigurationException("UNTS008", null, typeName,
                $"Lexical form selector type '{typeName}' has no usable constructor. Declare a public " +
                "constructor accepting a LexicalFormSelectorConfiguration, or a public parameterless constructor.");
        }

        /// <summary>Unwraps a reflection <see cref="TargetInvocationException"/> to its real cause for diagnostics.</summary>
        /// <param name="exception">The exception to unwrap.</param>
        private static string UnwrapMessage(Exception exception) =>
            exception is System.Reflection.TargetInvocationException { InnerException: { } inner } ? inner.Message : exception.Message;

        /// <summary>
        /// Converts the raw <see cref="XmlElement"/> captured by the DTO's <c>[XmlAnyElement]</c>
        /// for a <c>&lt;LexicalFormSelector&gt;&lt;Configuration&gt;</c> node into the public
        /// <see cref="XElement"/> shape exposed by <see cref="LexicalFormSelectorConfiguration"/>.
        /// </summary>
        /// <param name="element">The raw configuration element, or <see langword="null"/> when none was supplied.</param>
        private static XElement? XmlElementToXElement(XmlElement? element)
        {
            if (element == null)
                return null;

            using var reader = new XmlNodeReader(element);
            return XElement.Load(reader);
        }

        /// <summary>
        /// Safely enumerates types from an assembly.
        /// </summary>
        /// <param name="assembly">The assembly to inspect.</param>
        /// <returns>The loadable types from <paramref name="assembly"/>.</returns>
        private static IEnumerable<Type> SafeGetTypes(Assembly assembly)
        {
            try
            {
                return assembly.GetTypes();
            }
            catch (ReflectionTypeLoadException ex)
            {
                return ex.Types.OfType<Type>();
            }
        }
    }
}
