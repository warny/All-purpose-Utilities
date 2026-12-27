# Functionality index of `omy.Utils`

This index lists what the base library already provides, so that the other libraries of the solution reuse it instead of
redefining it. It names the types and functions; their exact contract (bounds, exceptions, culture) is in their XML documentation, and
[README.md](README.md) shows how to use the main ones.

**Before adding a helper to another library:**

1. Look for the need in [Find by need](#find-by-need), then for the details in the section of the namespace.
2. If a function exists, use it, after checking that its contract is the one you need: see
   [Behaviors to check before reusing](#behaviors-to-check-before-reusing).
3. If it almost fits, extend it in `Utils` rather than copying it.
4. If several libraries need something that is missing, add it to `Utils` and to this index.

Libraries that do not reference `Utils` (`Utils.Parser` and its companions, `Utils.Collections`, `Utils.Reflection`, `Utils.Xml`,
and the source generators) cannot use it without a new dependency.

## Find by need

| Need | Use |
| --- | --- |
| Greatest common divisor, modulo that is never negative, power of two, interpolation, clamp | `MathEx.Gcd`, `Mod`, `IsPowerOfTwo`, `Lerp`, `Clamp` |
| Minimum or maximum of more than two values | `MathEx.Min`, `MathEx.Max` |
| Round to a multiple of a step | `MathEx.Round`, `Floor`, `Ceiling` |
| Degrees, radians, grades; normalize an angle | `MathEx.Deg2Rad`, `MathEx.Rad2Deg`, `Trigonometry<T>`, `IAngleCalculator<T>` |
| Is this type (or value) numeric, integral, floating-point? | `NumberUtils`, `Types` |
| Is this numeric conversion a widening? | `NumberUtils.IsWideningNumericConversion` |
| Is a value between two bounds, or in a list? | `ObjectUtils.Between`, `In`, `NotIn` |
| Validate an argument | `Validations` (`value.Arg().MustNotBeNull()`, `ArgMustBeBetween`, ...) |
| Return a value or an error without an exception | `ReturnValue<T>`, `ReturnValue<T, E>` |
| Return a value of one type among several | `OneOf<...>` |
| Compare arrays or sequences by content | `ArrayEqualityComparers`, `EnumerableEqualityComparer<T>`, `ArrayComparer<T>` |
| Compare key/value pairs | `KeyValuePairComparer<K, V>` |
| Combine the hash codes of a sequence | `ObjectUtils.ComputeHash` |
| Difference between two arrays or two strings | `ArraysDifference<T>`, `StringDifference` |
| Cut, pad or trim an array, a span, a string | `ArrayUtils`, `SpanExtensions`, `StringExtensions` |
| Split a list while respecting nested brackets, and possibly string literals | `StringUtils.SplitCommaSeparatedList` |
| Closing bracket that matches an opening one | `StringUtils.FindClosingMarker` |
| Match `*` and `?` wildcards | `StringExtensions.Like`; on file paths, `PathUtils` |
| Split a command line | `StringUtils.ParseCommandLine` |
| Convert a string to a type known at run time | `StringConverter`, `Parsers` |
| Cache with eviction, or loaded on demand | `LRUCache<K, V>`, `CachedLoader<TKey, TValue>` |
| Dictionary readable in both directions | `DoubleIndexedDictionary<T1, T2>` |
| Set of integers, or of intervals | `IntRange<T>`, `Ranges<T>`, `DoubleRanges`, `DateTimeRanges` |
| Interval on a cyclic domain (hours of a day) | `CyclicRange<T>`, `TimeRange` |
| Start or end of a period, working days, Easter, weeks, Unix time | `DateUtils`, `WeekUtils` |
| Read or write a member that may be a field or a property | `PropertyOrFieldInfo`, `TypeEx.GetPropertyOrField` |
| Generic arguments with which a type implements a generic type | `TypeEx.GetGenericTypeDefinitionFor`, `TypeEx.IsDefinedBy` |
| Types of an assembly, tolerating the ones that do not load | `ReflectionEx.GetTypes` |
| Call a function chosen from the run-time type of its argument | `DelegateInvoker<TBaseArg, TResult>` |
| Build a loop, a member access or a conversion in an expression tree | `ExpressionEx` |
| Simplify, optimize, compare or transform expression trees | `ExpressionSimplifier`, `ExpressionOptimiser`, `ExpressionComparer`, `ExpressionTransformer` |
| Build or edit a URL and its query string | `UriBuilderEx`, `QueryString` |
| Run actions that are rolled back together | `TransactionExecutor`, `AsyncTransactionExecutor` |

## Behaviors to check before reusing

| Function | To know |
| --- | --- |
| `MathEx.Mod` | Meant for a positive divisor, for which the result is never negative. It computes `a % b + b`, which can overflow for a divisor close to the maximum of its type. |
| `IAngleCalculator<T>.NormalizeMinToMax` | The interval includes its lower bound and excludes the upper one: for radians, `π` becomes `-π`. |
| `NumberUtils.IsNativeNumericType`, `IsNativeIntegerType` | `Nullable<T>` is accepted and treated as `T`. |
| `TypeEx.GetGenericTypeDefinitionFor` | When a type implements the same generic interface several times, the arguments of one of them only are returned. |
| `MathEx.Min`, `MathEx.Max` | The values are passed in an array: avoid them in code executed for every pixel. |
| `PropertyOrFieldInfo` | Its construction compiles the getter and the setter: keep the instance instead of creating it at each access. |
| `ReflectionEx.GetTypes` | A type that does not load throws, unless a `loadErrors` collection is given. |
| `StringUtils.SplitCommaSeparatedList` | Unbalanced brackets throw a `FormatException`. String literals are ignored only with the overload that takes a pattern. |
| `DictionaryExtensions.GetOrAdd`, `TryUpdate` | They protect only against each other: the other accesses to the dictionary must be synchronized by the caller. |

## Index by namespace

### Global namespace

| Type | Content |
| --- | --- |
| `QuickComparer<TElement>` | Order comparison optimized for `IComparable` types and arrays, or with a custom comparer. |

### `Utils.Arrays`

| Type | Content |
| --- | --- |
| `ArrayUtils` | `Mid`, `Trim`, `TrimStart`, `TrimEnd`, `StartWith`, `EndWith`, `Copy`, `PadLeft`, `PadRight`, `Adjust`, `Replace` (subsequence), `ConvertToArrayOf` (strings to a typed array). |
| `ArrayEqualityComparers` | Ready-made content comparers: `Boolean`, `Byte`, `SByte`, `Int16`, `Int32`, `Int64`, `UInt16`, `UInt32`, `UInt64`, `Single`, `Double`, `Decimal`, `DateTime`, `Guid`, `Type`, `String`. |
| `ArrayComparer<T>` | Order comparison of two read-only collections. |
| `MultiDimensionalArrayEqualityComparer<T>` | Content equality of multi-dimensional arrays. |
| `KeyValuePairComparer<K, V>` | Equality of key/value pairs, with a comparer for the key and one for the value. |
| `ArrayAccessor<T>`, `ArrayAccessor<T, D>` | Multi-dimensional access over a one-dimensional array. |
| `ArraysDifference<T>`, `ArraysChange<T>`, `StringComparisonStatus` | Differences between two arrays: `GetDifferences`. |

### `Utils.Async`

| Type | Content |
| --- | --- |
| `IAsyncExecutor`, `AsyncExecutor` | `ExecuteParallelAsync`, `ExecuteSequentialAsync`, `ExecuteAsync` (parallel from a given number of tasks). |

### `Utils.Collections`

| Type | Content |
| --- | --- |
| `EnumerableEx` | `SlideEnumerateBy`, `HasManyElements`, `HasAtLeastElements`, `SkipTake`, `FollowedBy`, `PrecededBy`, `Pack`, `Unpack`, `Slice`, `Flatten`, `Replace` (subsequence), `Zip` (several sequences), `IsNullOrEmptyCollection`, `GetValueOrDefault`. |
| `Pack<T>` | A value and its number of consecutive repetitions. |
| `EnumerableComparer<T>`, `EnumerableEqualityComparer<T>` | Order and equality of sequences by content. |
| `DictionaryExtensions` | `GetOrAdd`, `TryUpdate` on a `Dictionary<TKey, TValue>`. |
| `LRUCache<K, V>` | Cache of limited size that evicts the least recently used entry. |
| `CachedLoader<TKey, TValue>` | Dictionary that loads its missing values with a `TryLoadValueDelegate`. |
| `DoubleIndexedDictionary<T1, T2>` | Two-way dictionary. |
| `IndexedList<K, V>` | List whose elements are also accessible by key. |
| `IDictionaryMap<K, V>`, `DictionaryMap<K, V>`, `MappedDictionary<K, V>` | Dictionary interface over custom handlers. |
| `IReadOnlyDictionaryMap<K, V>`, `ReadOnlyDictionaryMap<K, V>`, `ReadOnlyMappedDictionary<K, V>` | The same, read-only. |
| `ForwardFusion<T1, T2>`, `JoinType` | Join of two sorted sequences in one pass. |

### `Utils.Dates`

| Type | Content |
| --- | --- |
| `DateUtils` | `StartOf`, `EndOf` (see `PeriodTypeEnum`), `ToUnixTimeStamp`, `FromUnixTimeStamp`, `AddWorkingDays`, `NextWorkingDay`, `PreviousWorkingDay`, `ComputeEaster`, `ComputeEasterRange`. |
| `WeekUtils`, `Week` | `GetWeekOfYear`, `GetISOWeekOfYear`, `GetWeekDateRange`, `GetISOWeekDateRange`. |
| `ICalendarProvider` | Working and non-working days, to be implemented by the caller. |
| `DateFormula`, `DateFormulaExpression`, `DateFormulaStep`, `DateFormulaStepKind` | Textual date formulas: `Calculate`, `Parse`, `Compile`, `ToExpression`. |
| `DateFormulaLanguage`, `IDateFormulaLanguageProvider`, `JsonDateFormulaLanguageProvider` | Tokens of the date formulas for a culture. |

### `Utils.Expressions`

| Type | Content |
| --- | --- |
| `ExpressionEx` | Construction: `For`, `ForEach`, `While`, `Do`, `CreateConstant`, `CreateExpressionCall`, `CreateMemberExpression`, `CreateStaticExpression`, `TryGetConverter`, `TryGetConverterMethod`, `ExtractInnerExpression` (replaces the parameters of a lambda). |
| `ExpressionUtils` | `CheckConstant`, structural `Equals`. |
| `BlockExpressionBuilder` | Block with shared variables: `AddVariable`, `GetVariable`, `GetOrCreateVariable`, `Add`, `CreateBlock`. |
| `ExpressionOptimiser` | Exact, behavior-preserving rewrites: `Optimize`. |
| `ExpressionTransformer` | Base class of the rule-based transformers. Rules are declared with `ExpressionSignatureAttribute`, `ExpressionCallSignatureAttribute`, `ConstantNumericAttribute`, `ReturnTypeAttribute`, `FlattenAttribute`, `FlattenUnaryAttribute`, `UnaryOperatorBinding` and `CacheSubFlattenAttribute`; flattened chains use `FlattenedTerm` and `FlattenRuleDispatcher`. |
| `ExpressionBehaviorAnalysis`, `ExpressionBehavior`, `ExpressionBehaviors`, `DeterministicAttribute` | What an evaluation may do besides producing its value: `Analyze`, `AnalyzeInvocation`, `AnalyzeMethod`. |
| `ExpressionSimplifierOptions`, `ExpressionSimplifierOptionsExtensions`, `ExpressionTrustPolicy`, `ExpressionExceptionPreservation`, `ExpressionNaNFoldingMode` | Options of `ExpressionSimplifier`. |
| `ExpressionResourceLimits`, `ExpressionResourceLimitKind`, `ExpressionResourceLimitException` | Limits applied to one operation of the engine. |
| `ExpressionTransformTracing`, `ExpressionTraceScope`, `ExpressionTraceDetail`, `IExpressionTransformTracer`, `ExpressionTraceCollector`, `ExpressionTraceRetention` | Tracing of the transformations, opened with `Begin`. |
| `ExpressionTransformEvent`, `ExpressionTransformEventKind`, `ExpressionTransformOutcome`, `ExpressionTransformRuleInfo`, `ExpressionRuleRejection`, `ExpressionTraceScopeKind` | Content of the traces. |
| `ExpressionTraceExporter`, `ExpressionTraceExportOptions`, `ExpressionTraceFormatter` | Traces and expressions as text or JSON: `ToText`, `WriteText`, `ToJson`, `Format`. |
| `ExpressionTraceCycleAnalyzer`, `ExpressionTraceCycleOptions`, `ExpressionTraceCycleReport`, `ExpressionTraceRecurrence`, `ExpressionTracePeriod`, `ExpressionTraceLoopKind`, `ExpressionTraceRuleBalance` | Search for rewrites that do not terminate: `Analyze`, `ToText`. |
| `IExpressionCompiler`, `IDelegateCompiler`, `ITypeCompiler`, `IAssemblyCompiler` | Contracts of the compilers of source text. |
| `ExpressionCompilerContext` | Symbols shared by the expression compilers. |
| `InterpolatedStringParser`, `IInterpolatedStringPart`, `LiteralPart`, `FormattedPart` | Parts of an interpolated string. |
| `Parenthesis`, `ParserOptions` | Bracket pairs; operator priorities and type keywords. |
| `IResolver`, `ITypeFinder`, `IDistanceValue<T>` | Resolution of types, members and overloads. |
| `CompileException`, `ParseException`, `FindTypeException`, `ParseDuplicateParameterNameException`, `ParseNoEndException`, `ParseUnfindTypeException`, `ParseUnknownException`, `ParseUnmatchException`, `ParseWrongSymbolException` | Errors of parsing and compilation. |

### `Utils.Expressions.Resolvers`

| Type | Content |
| --- | --- |
| `DefaultResolver` | `ResolveType`, `GetConstructors`, `GetInstanceMethods`, `GetStaticMethods`, `SelectConstructor`, `SelectMethod`, `GetStaticPropertyOrField`, `GetInstancePropertyOrField`, `TryGetConstant`. |
| `TypeFinder` | `FindType`, `FindExtensionMethods` in a set of assemblies. |

### `Utils.Files`

| Type | Content |
| --- | --- |
| `PathUtils` | `EnumerateFiles`, `EnumerateDirectories`, `EnumerateFileSystemEntries` with wildcards in any segment of the path. |

### `Utils.Format`

| Type | Content |
| --- | --- |
| `CustomFormatter` | `ICustomFormatter` made of one delegate per type: `AddFormatter`. |
| `NullFormatter` | `ICustomFormatter` that only forwards. |
| `FormatProviderEx` | `GetFormat<T>`, `GetTextInfo`, `GetNumberFormatInfo`, `GetCompareInfo`, `GetDateTimeFormatInfo`. |
| `IStringFormatBuilder`, `StringFormatBuilder` | Compiles a format string into a delegate: `Create`. |

### `Utils.Mathematics`

| Type | Content |
| --- | --- |
| `MathEx` | `Mod`, `Gcd`, `Lcm`, `IsMultipleOf`, `IsPowerOfTwo`, `Round`, `RoundToSignificantDigits`, `Floor`, `Ceiling`, `Lerp`, `Min`, `Max`, `Clamp`, `ComputePascalTriangleLine`; constants `Deg2Rad`, `Rad2Deg`. |
| `IAngleCalculator<T>`, `Trigonometry<T>` | Trigonometric and hyperbolic functions and normalization of angles (`NormalizeMinToMax`, `Normalize0To2Max`) in `Radian`, `Degree`, `Grade`, or any other unit with `Get`. |
| `FloatingPointComparer<T>` | Comparison with a tolerance; `ForPrecision`. |
| `NullableIntEx` | Bounds of open intervals, where `null` is an infinity: `MinStartpoint`, `MaxStartpoint`, `MinEndpoint`, `MaxEndpoint`, `CompareStartpoint`, `CompareEndpoint`, `Less`, `LessOrEqual`, `GreaterOrEqual`, `Increment`, `Decrement`, `Parse`. |

### `Utils.Mathematics.Expressions`

| Type | Content |
| --- | --- |
| `ExpressionSimplifier` | Symbolic simplification: `Simplify`. |
| `ExpressionExtensions`, `ExpressionExtensionsException` | `Simplify` as an extension method, and the associated error. |
| `ExpressionComparer` | Structural equality of expressions. |

Derivation and integration are in `Utils.Mathematics`, the library, not in this one.

### `Utils.Net`

| Type | Content |
| --- | --- |
| `UriBuilderEx` | Editable URL with credentials, query and fragment: `GetFullUrl`, `GetUrlWithoutAuthorization`, `GetBasicAuthorizationBase64String`. |
| `QueryString`, `QueryString.QueryValues` | Query parameters, with several values per name. |
| `IpRange` | Range of IP addresses: `Parse`, `Contains`, enumeration. |
| `MailUtils` | `ParseMailAddress`, `ParseMailAddresses`, `AddRange`, and chained construction of a `MailMessage`: `To`, `CC`, `BCC`, `Subject`, `Body`, `Attachment`. |
| `MimeType` | MIME type and its parameters: `Parse`, `TryGetParameter`, `SetParameter`, `IsCompatibleWith`, `CreateTextPlain`, `CreateApplicationJson`, `CreateMultipart`. |
| `MimeDocument`, `MimePart`, `MimeReader`, `MimeWriter`, `IMimeFormatter` | Reading and writing of MIME documents. |
| `MimePartConverter`, `IMimePartConverter`, `IMimePartConverter<T>` | From a MIME part to an object. |
| `MimePartFactory`, `IMimePartSerializer`, `IMimePartSerializer<T>` | From an object to a MIME part. |

### `Utils.Numerics`

| Type | Content |
| --- | --- |
| `Number` | Rational number of arbitrary size: `Parse`, `TryParse`, `Abs`, `Pow`, `ToDecimal`, and the generic math interfaces. |

### `Utils.Objects`

| Type | Content |
| --- | --- |
| `Validations` | `Arg`, `Variable`, `ValueMustNotBeNull`, `ArgMustBe`, `ArgMustNotBe`, `ArgMustBeEqualsTo`, `ArgMustBeIn`, `ArgMustBeBetween`, `ArgMustBeLesserThan`, `ArgMustBeLesserOrEqualsThan`, `ArgMustBeGreaterThan`, `ArgMustBeGreaterOrEqualsThan`, `ArgMustBeANumber`, `ArgMustNotBeEmpty`, `ArgMustBeOfSize`, `ArgSizeMustBeMultipleOf`, `ValueSizeMustBeMultipleOf`, `ArgMustBeOfRank`, `ArgMustBeOfSizes`, `ArgMustBeOfBounds`, `MustBeOfRank`, `MustBeOfSize`. |
| `CheckBase<T>`, `Arg<T>`, `Variable<T>` | Results of `Arg()` and `Variable()`: `MustNotBeNull`, `Must`, `ThrowErrors`. |
| `ConstrainedValue<T>` | Base class of a value that validates itself. |
| `ObjectUtils` | `IsNullOrDefault`, `Do`, `DoAsync`, `ComputeHash`, `Swap`, `Between`, `In`, `NotIn`, `IndexOf`. |
| `NumberUtils` | `IsNumeric`, `IsNativeNumericType`, `IsNativeIntegerType`, `IsIntegralType`, `IsFloatingPointType`, `IsWideningNumericConversion`, `CompareNumeric`, `TryCompareNumeric`. |
| `Types` | Lists of types: `Number`, `SignedNumber`, `UnsignedNumber`, `FloatingPointNumber` and others; cached `Type` instances; `Nullable`. |
| `ReturnValue<T>`, `ReturnValue<T, E>` | A value or an error: `IsSuccess`, `IsError`, `Do`. |
| `OneOf<T1, T2>` to `OneOf<T1, ..., T8>` | A value of one type among two to eight: `Switch`. |
| `FluentExtensions`, `FluentResult<T>` | Chained tests: `Success`, `Failure`, `Test`, `IsNull`, `IsNotNull`, `IsIn`, `IsNotIn`, `IsEqualTo`, `IsLowerThan`, `IsLowerOrEqualsThan`, `IsGreaterThan`, `IsGreaterOrEqualsThan`, `NullOrEmptyToNull`, `NullOrWhiteSpaceToNull`. |
| `Parsers` | String to a type: `CanParse`, `Parse`, `ParseOrDefault`. |
| `IConverter`, `SimpleConverter`, `ConverterBase`, `ConverterAggregator` | Conversions between types known at run time. See also `Utils.String.StringConverter`. |
| `BitConverterEx` | Bytes of `decimal`, `Int128` and `UInt128`: `GetBytes`, `ToDecimal`, `ToInt128`, `ToUInt128`. |
| `Bytes`, `BytesExtensions` | Read-only sequence of bytes compared by content: `ToBytes`, `AsBytes`, `Join`. |
| `Enumerators` | `Enumerate` (textual or numeric range), `EnumerateCount`. |
| `QuickEqualityComparer<TElement>` | Equality optimized for `IEquatable`, `IComparable` and arrays. |
| `SpanExtensions` | `Trim`, `TrimStart`, `TrimEnd` (by predicate), `Mid` on `ReadOnlySpan<T>`. |

### `Utils.Randomization`

| Type | Content |
| --- | --- |
| `RandomExtensions` | `RandomString`, `RandomArray`, `RandomFrom`, `NextBytes`, `RandomByte`, `RandomShort`, `RandomInt`, `RandomLong`, `RandomUShort`, `RandomUInt`, `RandomULong`, `RandomFloat`, `RandomDouble`. |
| `DistributedRandom` | Random numbers that follow a given distribution. |

### `Utils.Range`

| Type | Content |
| --- | --- |
| `IRange<T>`, `Range<T>` | One interval, with inclusive or exclusive bounds: `Contains`, `Overlap`, `Intersect`. |
| `Ranges<T>`, `DoubleRanges`, `SingleRanges`, `DateTimeRanges` | Sets of intervals: `Add`, `Remove`, `Union`, `Intersect`, `Except`, `SymmetricDifference`; the last three types also have `Parse`. |
| `IntRange<T>` | Set of integers with open bounds: `TryParse`, `Contains`, `Union`, `Intersect`, `Except`, `SymmetricDifference`, `Complement`. |
| `CyclicRange<T>`, `TimeRange` | Interval on a cyclic domain, which may go through the end of the cycle. |
| `RangeUtils`, `ReadOnlyRange<T>` | View over a part of a list: `Between`, `From`, `To`, `Backward`. |

### `Utils.Reflection`

This namespace of `omy.Utils` is distinct from the `Utils.Reflection` library, which maps native functions.

| Type | Content |
| --- | --- |
| `PropertyOrFieldInfo` | A field or a property seen as one kind of member: `GetValue`, `SetValue`, `GetCustomAttribute`, `GetCustomAttributes`. |
| `TypeEx` | `GetPropertiesOrFields`, `GetPropertyOrField`, `GetUnderlyingType`, `IsAssignableFromEx`, `IsDefinedBy`, `GetGenericTypeDefinitionFor`, `GetStaticMethods`, `GetStaticMethod`. |
| `ReflectionEx` | `GetTypeOf` (a member), `GetDirectInterfaces`, `GetTypeHierarchy`, `GetTypes`, `LoadAssemblies`. |
| `DelegateInvoker<TBaseArg, TResult>`, `MultiDelegateInvoker<TBaseArg, TResult>`, `ExtendedInvoker<TResult>` | Call of the delegates registered for the run-time types of the arguments. |

### `Utils.Resources`

| Type | Content |
| --- | --- |
| `ExternalResource` | Reads the values of a `.resx` file as a read-only dictionary. |

### `Utils.Security`

| Type | Content |
| --- | --- |
| `Authenticator` | One-time passwords (TOTP): `GoogleAuthenticator`, `GoogleAuthenticatorSha256`, `ComputeAuthenticator`, `VerifyAuthenticator`, `ExportKey`. |

### `Utils.String`

| Type | Content |
| --- | --- |
| `StringExtensions` | `Like`, `Trim`, `TrimStart`, `TrimEnd` (by predicate), `AddPrefix`, `AddSuffix`, `RemovePrefix`, `RemoveSuffix`, `Mid`, `Left`, `Right`, `Align`, `FirstLetterUpperCase`, `IsNullOrEmpty`, `IsNullOrWhiteSpace`, `ToDefaultIfNullOrEmpty`, `ToDefaultIfNullOrWhiteSpace`, `ToDefaultIfIn`, `ToDefaultIfNotIn`, `IsNumber`, `PurgeString`, `RemoveSpecialChars`, `KeepOnlyChars`. |
| `StringUtils` | `TrimBrackets`, `SplitCommaSeparatedList`, `FindClosingMarker`, `Mask` (hides the matches of a pattern without moving the rest), `ParseCommandLine`, `ToPlural`, `EscapeForRegex`. |
| `Brackets` | Pair of characters that delimits a block. |
| `StringConverter` | Conversion of strings to types known at run time: `Add`, `CanConvert`, `Convert`, `TryConvert`. |
| `StringDifference`, `StringChange`, `StringComparisonStatus` | Differences between two strings. |
| `CharsComparer`, `CharsEqualityComparer` | Order and equality of sequences of characters. |

### `Utils.Transactions`

| Type | Content |
| --- | --- |
| `ITransactionalAction`, `TransactionExecutor` | Actions committed together, or rolled back if one fails: `Execute`. |
| `IAsyncTransactionalAction`, `AsyncTransactionExecutor` | The same, asynchronous: `ExecuteAsync`. |
| `TransactionException` | Failure of a transaction. |

## Keeping this index up to date

Update this file in the change that adds, renames or removes a public type or function of `Utils`.
