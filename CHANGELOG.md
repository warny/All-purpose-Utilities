# Changelog

All notable changes to this project will be documented in this file.

## [Unreleased]

## [2.0.0]

First stable release of the synchronized `omy.Utils` product train. This section lists the changes since the
published `2.0.0-rc.1`; `2.0.0-rc.2` was prepared but never published. Coming from 1.x, read the
[migration guide](docs/releasing/MigrationTo2.0.md) and the [accepted API breaks](docs/releasing/AcceptedApiBreaks.md).

### Fixed — `omy.Utils.Parser`

- A non-greedy quantifier of a lexer rule is repeated until what follows it matches: `'/*' .*? '*/'` only matched comments of one
  character. A non-greedy quantifier that ends its sequence stops at its minimum: `*?` and `??` consumed one repetition.
- A comment ending with `**/`, or written `/**/`, in a grammar converted at run time no longer hides the rules that follow it.

### Fixed — `omy.Utils.Expressions.CSyntax`, `omy.Utils.Expressions.VBSyntax`, `omy.Utils.Data`

- Block comments `/* ... */` are accepted in C# and Visual Basic expressions and in SQL queries.

### Fixed — `omy.Utils.Expressions.CSyntax`, `omy.Utils.Expressions.VBSyntax`

- The iterator of a `foreach` (`For Each`) loop without a declared type takes the element type of a collection typed as
  `IEnumerable<T>` itself; it was `object`.
- Separators and brackets inside string literals, character literals and comments no longer split an argument list or a loop header:
  `f("a,b", 1)` and `f("a(b", 1)` compile.

### Added — `omy.Utils`

- `StringUtils.SplitCommaSeparatedList` has an overload that ignores the matches of a pattern, such as string literals;
  `StringUtils.FindClosingMarker` and `StringUtils.Mask` are new.

### Fixed — `omy.Utils`

- `TypeEx.GetGenericTypeDefinitionFor` examines the type itself when an interface is searched: `IEnumerable<int>` gives `int` for
  `IEnumerable<>`; it gave `null`.

### Changed — functions redefined outside `omy.Utils`

- The other libraries reuse the functions of `omy.Utils` instead of their own copies.
- `ExpressionExtensionsException` was declared by both `omy.Utils` and `omy.Utils.Mathematics` under the same full name, which made it
  ambiguous. Only the first one remains; the second library forwards to it, so compiled code keeps working.

### Documentation

- `Utils/Functionality.md` lists the types and functions available in `omy.Utils`, by need and by namespace.
- The links of the package READMEs to the repository documents work on nuget.org.

### Security — `omy.Utils.Parser` (`FileSystemGrammarSourceResolver`: allowed directories)
- **Behavior change**: the text of a grammar could make the resolver read any file (`tokenVocab='../../x'`, an absolute path). A name
  now only designates a file of the root directory, of the directory of the program, or of their subdirectories; any other
  path is not found (`UP0010`). `Antlr4GrammarProjectCompiler.ParseFromFile` and `CompileFromFile` follow this rule.
- A second constructor replaces the directory of the program with a list of allowed directories, and
  `FileSystemGrammarSourceResolver.CreateUnrestricted` removes the restriction.
- A grammar that is not in the root directory is searched in the allowed directories. `*` and `?` in a name are no longer a
  search pattern.

### Added — maintenance
- [Versioning, support, urgent fixes, and withdrawal of a version](docs/releasing/Maintenance.md), a bug report form, and a reduced
  [dependency inventory](docs/releasing/DependencyInventory.md) whose check is part of the release-script tests.
- The [catalogue of parser diagnostics](Utils.Parser.Diagnostics/README.md) lists every code; it lacked 14 of them.

### Fixed — `omy.Utils.OData`
- The package description no longer says that the package is a pre-release.

### Added — `omy.Utils.Parser` (built-in `EOF`)
- A rule can use `EOF` without declaring it (`eval : expression EOF ;`): it was refused as an unknown rule. It matches the end of the
  input, consumes nothing, and gives an empty `LexerNode` whose rule is named `EOF`. A declared `EOF` rule keeps its own meaning.

### Fixed — `omy.Utils.Parser`, `omy.Utils.Parser.Generators` (character classes)
- `Antlr4GrammarConverter` accepts character classes in lexer rules (`ID : [a-zA-Z_] [a-zA-Z_0-9]* ;`), which it refused with a
  parse error. An invalid class (`[z-a]`, a wrong `\uXXXX`) or an unsupported one (`\p{…}`, `\u{…}`) is refused with an explicit error.
- The generator no longer drops a class that follows a token name (`ID : LETTER [0-9]* ;`), and reads `\uXXXX` in a class.
- A class that contains the last character (`[\u0000-\uFFFF]`) no longer makes the generator loop forever.

### Changed — release infrastructure
- The Visual Studio extension leaves its provisional `0.0.x` series and uses the version of the product train.
- The SourceLink gate retries when the source host is temporarily unavailable; any other failure still stops it at once.

### Added — `omy.Utils` (`IntRange<T>.TryParse`)
- Strict parsing, with the default separators or those of a culture: a text that is not entirely valid is refused, where the
  constructors skip what they do not recognize (`1 - 5` gives `5` with a constructor, `1-5` with `TryParse`).
- `TryParse` and the constructors accept bounds between parentheses: `(-5)-(-1)` is `-5--1`.
- `TryParse` reads the negative sign of the culture even when it starts with a hyphen.

### Fixed — `omy.Utils` (`IntRange<T>`: open and negative bounds)
- Enumerating a range that contains the largest value of the type never ended (`250-255` for `byte`).
- An open lower bound was compared as +∞: `-`, `^` and `~` lost it (`~(0-∞)` was empty), `∞-5 | 6-9` was not merged and `Contains`
  missed the intervals after the first one (`12` in `∞-5;10-∞`).
- `-` skipped some intervals to remove (`1-10` minus `0-2;5` gave `3-10`), and never ended when the largest value of the type was
  removed from an interval open on the right.
- Negative bounds are parsed: `-5--1`, `∞--1`; the sign was ignored. `ParseRangeExpression` therefore accepts `..-1` and `-5..-1`.

### Fixed — `omy.Utils`, `omy.Utils.Net`, `omy.Utils.IO` (defects found while removing the build warnings)
- `DNSElementsComparer`: a difference in a member declared before an array was forgotten when the arrays were equal, so
  `DNSHeader.MergeRecordsFrom` could drop a distinct record; `GetHashCode` threw for a record holding an array or an unset member.
- `DNSFactory` built from types or assemblies had no lookup table, so every lookup threw; a combined factory now also gives `DNSTypes`.
- `CachedLoader`: without a loader, or after a failed load, a missing key is reported as not found every time and nothing is cached.
- `DefaultResolver.ResolveType` returns `null` for `Unknown?`, `Unknown[]` and `List<Unknown>` instead of throwing.
- `Parsers.ParseOrDefault` with a null provider array uses the current culture; `QueryValues.Add` works on a detached instance.
- `BaseDecoderStream.Encoding` is UTF-16, as for `StringWriter`, instead of `null`.

### Added — `omy.Utils.Net` (`DNSText.ParseRecord`)
- Parses one line and returns a `ReturnValue` that holds the record or the reason why there is none; `ParseLine` still returns `null`.

### Changed — nullable annotations
- Members that could already be `null` are declared nullable (e.g. `FieldAttribute.Name`, `GlyphBase.Contours`, `IFont.GetGlyph`,
  `UriBuilderEx.Username`, the optional sections of `LanguageType`): callers may get new nullable warnings.

### Added — `omy.Utils.Mathematics` (`ExpressionIntegration<T>`: products and quotients)
- A product or quotient is integrated as one flat chain (`[Flatten]` rule): the factors that do not read the variable leave the integral
  and the powers of the variable are gathered, whatever the parentheses and the order. `a * x`, `x * x`, `(a * x) / b`, `a / x`, `1 / (2 * x)` and
  `sin(x) * a * 2` were refused with a `NotSupportedException`.
- An expression that does not read the variable (`a * b`, `sin(a)`) is integrated as a constant when its evaluation is deterministic and has
  no side effect (`docs/expressions/FlattenArchitecture.md` §22).

### Added — `omy.Utils` (`ExpressionSimplifierOptions`: every option of the simplifier in one object)
- `PolynomialFactoring` (`x**2 - 5*x + 6` gives `(-3 + x) * (-2 + x)`) and `CommonDivisorFactoring` (`6*x + 9*y` gives
  `3 * (2*x + 3*y)`): the M4 and C1 factorings below become public options, off by default.
- `SimplifyQuotedExpressions` and `ResourceLimits` can be given in the options too.
- Chained writing: `new ExpressionSimplifierOptions().PolynomialFactoring().NaNFoldingMode(…)`, one method per property.
- Constructor `new ExpressionSimplifier(options)`; `new ExpressionSimplifier(new() { … })` means the options. **Source-breaking**: a call that
  passed limits as `new() { MaxDepth = … }`, without their type name, must now write `new ExpressionResourceLimits { … }`.

### Changed — `omy.Utils` (`ExpressionSimplifier`, the constant carries the sign)
- The constant of a product or quotient carries its sign, as `-(4)` gives `-4`: `-(4 * x)` gives `-4 * x`, `-(x / 2)` gives `x / -2`,
  `-(3 / x)` gives `-3 / x`, `-(y / (2 * x))` gives `y / (-2 * x)`, alone and in sums (`a - x / 2` gives `a + (x / -2)`), for `double`, `float`,
  `decimal`, `int`, `long` and `short`. The values are the same; code that compares the text or the shape of a result must expect the new form.
  Without a constant (`-(x * y)`) nothing changes, nor in a simplifier derived from `ExpressionSimplifier`
  (`docs/expressions/SimplifierFlatten.md` §45.1).

### Changed — `omy.Utils` (`ExpressionSimplifier`, consolidation: M2b, M3, Flatten C1, M4)
- M2b (L-16c): the dispersed occurrences of a composite power base join their power whatever the association of the source:
  `(a*b)**x * Sin(z) * (a*b)` and `(a*b)**x * Sin(z) * a * b` give `((a * b) ** (1 + x)) * Sin(z)`, `a*a*b*b*(a*b)**x` gives
  `(a * b) ** (2 + x)`, `(a/b)**x * a/b` gives `(a / b) ** (1 + x)` (before: the factors stayed apart).
- M2b (L-14): the inverse bases of the quotient expansion are multiplicities: `(a/b)**2 + a/b` gives `(a * (1 + (a / b))) / b`,
  `x/y**2 + z/y` gives `(z + (x / y)) / y`; chains of linear quotients alone keep their results.
- M2b: integer powers of small sums are factored with their sum factors: `(a+b)**3 + (a+b)**2` gives `(1 + (a + b)) * ((a + b) ** 2)`,
  `(a+b)**2 + c*(a+b)` gives `(a + b) * (a + (b + c))`; sum factors alone keep the historical refusal.
- M3 (L-11, P2): a negative leading coefficient absorbs the negation of its product or quotient (`(-2) * (-x)` gives `2 * x`, was
  `-(-2 * x)`), and two signs cancel across a constant denominator (`-(x / -2)` gives `x / 2`, `-(sin(x) / -2)` gives `sin(x) / 2`,
  `(-3 * x) / -2` gives `(3 * x) / 2`); a lone
  sign written in a constant stays there (`x / -2` is unchanged).
- Flatten C1 (opt-in `CommonDivisorFactoring`, off): the common coefficient divisor of a linear chain (`6*x + 9*y` →
  `3 * ((2 * x) + (3 * y))`); off by default because the Flatten result would no longer be the level by level result (§46.2).
- M4 (opt-in `PolynomialFactoring`, off): factoring of one-parameter polynomials over the rationals (degree 2
  discriminant, degree 3 rational roots, integer roots in -10..10 for any degree, degree 4 factors of degree 1 and 2 from the values at
  -10..10 (Kronecker: `x ** 4 + 4` gives `(x ** 2 - 2 x + 2) * (x ** 2 + 2 x + 2)`), `u = x ** d`, multiplicities, sparse projection;
  identical runtime sub-functions as the variable: `cos(x) ** 2 - 2 cos(x) + 1` gives `(cos(x) - 1) ** 2`; separable sums complete their
  squares, the constants left over as a constant term: `x ** 2 + cos(x) ** 2 + 2 x - 2 cos(x) + 2` gives `(x + 1) ** 2 + (cos(x) - 1) ** 2`,
  and `+ 3` gives the same squares `+ 1`; a difference of two such squares is a product: `x ** 2 + 2 x - cos(x) ** 2 + 2 cos(x)` gives
  `(x - cos(x) + 2) * (x + cos(x))`; squares are completed only when two groups complete or no constant remains, with shares of at most
  1,000,000 in total (unless the source holds a larger constant), and after `sin(x) ** 2 + cos(x) ** 2 = 1`);
  `x**2 - 5*x + 6` gives `(-3 + x) * (-2 + x)`. Off by default: the factored form rounds and overflows differently (D7, §47).
- Internal switches `CompositeBaseRecognitionDisabled`, `InverseBaseMultiplicityDisabled`, `SumPowerFactoringDisabled`,
  `MultiplicativeCompletenessDisabled` (the three) and `CanonicalSignConventionDisabled` restore `master` `79c946b9`
  (`docs/expressions/SimplifierFlatten.md` §44–§48).
### Changed — `omy.Utils` (`ExpressionSimplifier`, completeness of the global factoring, mission M2 — FACTORING-COMPLETENESS)
- H: the coefficient of a binary factoring has its common factors searched in the call that builds it: `(2 + 2*(y*(x1 + x2))) + 2*y`
  gives `2 * (1 + (y * (1 + (x1 + x2))))` and `2*(b + y1) + 2*(c + y1) + 2*(b + y2) + 2*(c + y2)` gives `4 * (b + (y1 + (c + y2)))` in one
  call (two before); gen#3666 (L-17) converges in one call. Never while user code is reachable, never for a coefficient holding a constant
  call, never past 32 nodes of an undecided coefficient (the constant calls are now detected on the coefficients holding a subtraction
  too: `z*(cos(0.5) - x) + z*(y*cos(0.5))` keeps its historical result, and inside the composite terms K admits: `z*(a + x*cos(0.5))` A completion that would make a coefficient a numeric multiple of
  one sum is kept for the root of the chain, so the enclosing levels still share its coefficient: `m2coef` n = 8 gives 23 nodes in one call
  (43 before M2). Three fixed points stay larger than before (`p3grow` n = 3, 4, 8: a factored group `2 * (1 + (x1 + x2))` is not
  redistributed).
- D: the greatest common divisor of the integer-valued `double` coefficients (at most 2^53) of a whole factorable chain is factored out:
  `6*a*x + 9*a*y + b` gives `b + (3 * (a * ((2 * x) + (3 * y))))`, `6*x*z + 9*y*z` gives `3 * (z * ((2 * x) + (3 * y)))`; the constant
  terms of a residue sum take part (`6*a*x + 9*a + b` gives `b + (3 * (a * (3 + (2 * x))))`, `-2*x + 2*x*y` gives `2 * (x * (-1 + y))`). Linear chains
  (`6*x + 9*y`), the parts of a refused chain and the other types keep their results.
- B: an integer power (2 to 2^53) of an inert runtime call is a multiplicity of that call: `Sin(x)**2 + Sin(x)` gives `(1 + Sin(x)) * Sin(x)`.
  A chain holding both a sine and a cosine square stays level by level (`Sin(x)**2 + Cos(x)**2`); powers of sums are not admitted.
- E/G: a sum factor whose terms are dispersed in the chain is recognized: every grouping of `x`, `y`, `a*(x + y)` gives `(1 + a) * (x + y)`,
  `(x + y)*a - (x + y)` gives `(-1 + a) * (x + y)`, `a*x + a*y + x + y` gives `(1 + a) * (x + y)`, `(a + b) + z + y*(a + b)` gives
  `z + ((1 + y) * (a + b))`; at most 16 chain terms and sums of at most 8 terms, never in a comparer simplification or with reachable user code.
- Stability campaign: 18 → 11 cases not stable after one call (`docs/expressions/SimplifierFlatten.md` §43); the 11 left are behind the
  32-node bound of the P3 extraction, which is not raised. Internal switches `CoefficientCommonFactorsDisabled`, `CoefficientGcdDisabled`,
  `AtomicBaseMultiplicityDisabled`, `CompositeGroupRecognitionDisabled` and `FactoringCompletenessDisabled` (all four) restore `master`.

### Changed — `omy.Utils` (`ExpressionSimplifier`, convergence of the finishing, mission M1 — CONVERGENCE)
- R2: a division the finishing declines because an operand is a special constant (`Infinity`, `NaN`) no longer keeps a divisor `1`:
  `(1 / 0) / (-1 / x)` gives `-(Infinity * x)` in one call (it gave `-((Infinity * x) / 1)`, finished by the next call). The special
  constants are still never netted by the normalization; only the existing rule `x / 1 → x` is applied to the rebuilt division.
- R3: the reciprocal `1 / d` prepared from `d ** -1` (or `Math.Pow(d, -1)`) is merged with the identical terms of its chain:
  `x ** -1 + x ** -1` gives `2 / x` and `x ** -1 + x ** -1 + x ** -1` gives `3 / x` in one call (the historical fixed point of the second
  was `(1 / x) + (2 / x)`). Only `double` reciprocals of numerator exactly `1` over a non-constant mergeable factor; reciprocals are never
  factored, and a sum of coefficients that is not exact keeps the terms apart (`2^53 / x + 1 / x` unchanged).
- KM: the coefficient of a binary factoring holding small inert calls (`Sin(x)`, `Sin(x + y)`, at most 31 nodes of runtime arithmetic and
  calls, proven inert) is ordered and merged in the same call, without any common-factor search: `2 * sin(x) + 2 * (1 + sin(x))` gives
  `2 * (1 + (2 * Sin(x)))` in one call. Products and quotients holding sums stay refused, and nothing is admitted while user code is
  reachable in the operation.
- L-19: the decision of the coefficient (no subtraction or negation, fewer than two constants) and its K admission are one iterative walk,
  each visit charged to the structural budget, stopping at the first decisive node and linear on shared spines (the former four
  recursive walks were uncharged and expanded DAGs occurrence by occurrence). The decisions are unchanged.
- Stability campaign: see `docs/expressions/SimplifierFlatten.md` §42 for the cases converging in one call; gen#3666 (L-17) stays in
  mission M2 (its coefficient holds a subtraction, outside K by design).
### Changed — `omy.Utils` (`ExpressionSimplifier`, coherent treatment of powers, mission FLATTEN-POWER)
- L-20: the observed comparison memo (P15) admits the ordinary power (`x ** y`, whose method is `Math.Pow`) and the predefined `decimal`
  operators, the provenance of the method checked before anything is read; a user-defined or impersonated operator is still refused.
  `(x0 ** 2) * Sin(z)` on the levels of a long product no longer escapes both comparison memos (16,400 → 222 transformation visits at
  12 factors with the multiplicative rule groups off).
- L-21: `Math.Pow(a, b)` and `double.Pow(a, b)` are converted into the power node on their prepared arguments, never prepared a second
  time; the three representations of a power give the same results (they were already inert for the effect analysis).
- L-16b: a raw ordinary power of a fractional or symbolic exponent (`x ** 0.5`, `x ** y`, `Math.Pow(x, y)`) is an atomic factor of the
  multiplicative normal form instead of refusing its chain, and the factors of one base are merged wherever they stand:
  `x ** a * Sin(z) * x ** b` gives `(x ** (a + b)) * Sin(z)` in one call, `x * y * x ** 0.5` gives `y * (x ** 1.5)`. The merges are those
  the binary rule made for adjacent factors; a power of a power is never merged with its base (`(x ** a) ** 2` stays), the two sides of a
  quotient are never merged (`x ** a / x ** b` stays), a power of a product by a non-integer exponent is never distributed, and a
  power of a composite base (a product, a quotient, a negation, a power) keeps the levels and their merges (`(z / w) * (z / w) ** x`
  gives `(z / w) ** (1 + x)` as before). Families
  `(x0 ** 0.5) * Sin(z)` on the levels of a long product: 16,400 transformation visits at 12 factors (exponential) → 6, constant up to
  512 factors; long products of powers of one base sum their exponents once (linear). `docs/expressions/SimplifierFlatten.md` §41.
- Review of the mission (§41.10): the powers of one base are merged once per form (a second merge of the rebuilt form rounded
  multiplicities beyond `2^53`); an occurrence kept apart at the `2^53` bound joins the group of its base, and a group whose integer part
  (the constants of its exponents included) would exceed `2^53` keeps its factors apart, so no integer multiplicity is ever rounded
  (`x ** 2^53 * x * x ** a` stays `(x ** 2^53) * (x ** (1 + a))`, where the binary rules gave `x ** (2^53 + a)`); the walk of the merged
  exponents is bounded (4,096 nodes), charged node by node and stops collecting at the first non-linear term; a merge result that is not
  a power of its base meets the equal factors and the pair rules in the same call (`Sin ** a * Sin ** (1 - a) / Cos` gives `Tan`).

### Changed — `omy.Utils` (`ExpressionSimplifier`, multiplicative rule groups, mission FLATTEN-MULT-GROUPS)
- A product or quotient of `double` factors holding inert calls (`Sin`, `Cos`, `Tan`, …) is normalized once instead of level by level:
  `x1 * (x2 * (… * ((x0 ** 2) * Sin(z))))` no longer takes exponential time (L-16: 16,400 transformation visits at 12 factors before,
  3 now; linear up to the 1,024-leaf bound, whatever the association, first and second call).
- The trigonometric pair rules apply to distant factors, with their orientation and multiplicities: `(a * Sin(x) * b) / Cos(x)` gives
  `a * (b * Tan(x))`, `Sin(x) ** 3 / Cos(x) ** 2` gives `(Tan(x) ** 2) * Sin(x)`, `Sin(x) * Cos(x) * Tan(x)` gives `Sin(x) ** 2`. A pair
  is offered to a rule only when its declared signatures fit both factors; the rules still validate it. An observable call, user code
  reachable in the operation, another type or a special constant keeps the historical treatment. `docs/expressions/SimplifierFlatten.md` §40.
- Review of the mission: at most 256 pair dispatches per product, checked before each one; the pairs are searched in canonical order and
  a search reaching a bound is undone, so the result does not depend on the order of the factors (a fixed point after one call); the
  pair preselection never converts a numeric constant of a user type nor reads a dynamic method; candidates are examined only against
  those sharing a rule, and consumed factors not at all.

### Added — `omy.Utils` (`ExpressionTransformer`, internal)
- The declarative preselection of the pair rules of a flatten group (`FlattenPairRules`, internal): rules classified from their
  declarations (selective, generic, unselectable), operand fits computed by the dispatch's own parameter checks, preselected pairs
  dispatched through the shared dispatch. No public API change. `docs/expressions/FlattenArchitecture.md`, "Pair rules".

### Fixed — `omy.Utils` (`ExpressionSimplifier`, finalization of #740, mission FLATTEN-SUBCACHE-FINAL)
- A sum of terms holding several powers of one base beyond `2 ** 53` (`x ** 2^53 * x * a + x ** 2^53 * x * b`) lost a factor when the
  common power was factored (the exact multiplicity was rebuilt through a `double`): the factored multiplicity is now bounded by `2 ** 53`
  and the residue keeps the rest.
- `(1E-300 * (a + b)) / (1E+300 * (a + b))` and similar chains whose coefficients' quotient vanishes or becomes `NaN` once the factors
  cancel are simplified in one call, without preparing their factors twice.
- A negative integer power of a product or quotient whose distributed coefficient overflows, and a factored coefficient holding a call
  of constant arguments, take one call instead of two.
- The memo of factoring analyses and the opaque annotations of the sub-flatten cache are removed (no consumer); the extraction cache is
  unchanged. `docs/expressions/SimplifierFlatten.md` §39.
- The admission of a factored coefficient holding calls of constant arguments no longer collects every term of a long coefficient to
  refuse it: it shares the bounded walk of the other coefficient admissions (at most 32 nodes, the 16-term bound counted over both
  coefficients, a stop at the first refused term); same decisions (R16, §39.8).

### Added — `omy.Utils` (`ExpressionTransformer` sub-flatten cache, mission FLATTEN-SUBCACHE)
- `CacheSubFlattenAttribute`: a `[Flatten]` rule may declare, by its direct operation, a flatten group whose extractions it wants kept
  while it runs (`[CacheSubFlatten(ExpressionType.Multiply)]`). The extractions of that group are kept by node identity for the operation
  and reused; the cache is lazy, bounded (4,096 extractions, 65,536 terms), detached by every nested public operation and dropped when the
  declaring rule ends. Invalid declarations (orphan, static, inverse or unary operation, unknown or own group, repeated) fail the
  construction of the transformer. A reused extraction is charged one structural visit per term; a retained array is never handed to a
  rule. `docs/expressions/FlattenArchitecture.md`.

### Changed — `omy.Utils` (`ExpressionSimplifier`, consolidation of #740, mission FLATTEN-SUBCACHE)
- The additive rule retains the multiplicative extractions of its terms; the global factoring builds one analysis per term (factors,
  keys and base multiplicities in one pass) instead of walking the factors per base and per round (`a*x1*...*xn + a*y1*...*yn`: −87 %
  structural work at 128 factors).
- Atomic factors are grouped by the parameters they hold, then by canonical key, before any comparison (a product of 64 distinct
  `Sin(xi)`: no comparison instead of 679,056).
- A vanishing or `NaN` coefficient after an atomic factor was prepared (`(a + b) * (1E-300 * 1E-300)`) is finished in the same call
  without preparing it again; a regrouping of constants is seen by the user-code guard.
- Seven cases that took two calls since the review of #740 take one (`2 * (1 / (x ** 2))` gives `2 / (x ** 2)`, the reciprocal of a
  distributed power, `z * z ** (1E+300 + x)`, a factored coefficient holding a power and a quotient); a raw call times a long product
  is treated in linear time (L-15). Not stable after one call on the convergence corpus: 94 on `master`, 53 now.
  `docs/expressions/SimplifierFlatten.md` §38.

### Changed — `omy.Utils` (`ExpressionSimplifier` global multiplicative normalization, mission FLATTEN-MULT-GLOBAL)
- The multiplicative chains of ordinary `double` products and quotients are normalized as a whole by a declarative
  `[Flatten(Multiply, Divide)]` rule: every occurrence of a parameter is merged whatever its association, its distance or its side of
  a quotient, integer powers of products, quotients, powers and negations are distributed, and the chain is rebuilt once as a product
  of powers or a quotient of such products. `((a * b) * c) * (a * (b * c))`, `a * (b * (c * (a * (b * c))))` and `(a * b * c) ** 2`
  all give `(a ** 2) * ((b ** 2) * (c ** 2))`; `(a * b) ** 2 * (a * c) ** 3` gives `(b ** 2) * ((c ** 3) * (a ** 5))`;
  `((a * b) * (c / d)) / (e * (a / b))` gives `(c * (b ** 2)) / (d * e)`.
- **Results change** in that domain: direct and inverted occurrences cancel (`(a * b) / (c * a)` gives `b / c`, `x / x` gives `1`;
  the identities `x ** a * x ** b = x ** (a + b)` and `x ** 0 = 1` of the symbolic-equivalence contract, valid for a finite non-zero
  `x`), a power of a product is distributed (`(a * b) ** 2` gives `(a ** 2) * (b ** 2)`), and the global factoring treats an
  integer power of a parameter as a multiplicity of its base (`x ** 2 + x` gives `x * (1 + x)`). Only integer exponents up to `2 ** 53`
  are distributed or merged (`((-2) * (-8)) ** 0.5` stays `4`, symbolic exponents are kept), leaves are parameters, finite
  non-zero constants and inert atomic factors (sums, total math calls), equivalent atomic factors being merged
  (`(x + c) * y * (c + x)` gives `y * ((x + c) ** 2)`). Every admissible chain is normalized, so a product of a quotient is one
  quotient whatever its association (`(a / b) * c` gives `(a * c) / b`, was `c * (a / b)`; a numeric coefficient stays outside:
  `x / (y / 2)` gives `2 * (x / y)`). The global factoring counts the multiplicity of a base across factors
  (`(a * b * a) + a ** 2` gives `(1 + b) * (a ** 2)`) and factors the numerators of quotients over one denominator
  (`(a * b) / c + (a * d) / c` gives `(a * (b + d)) / c`). Other types, custom, checked and lifted operators, integer and `decimal`
  divisions are unchanged; no user code runs and no observable evaluation is moved (`F(x) * 1` with an unannotated `F` is still
  kept by the default). Long products are much cheaper (a left comb of 258 factors: 64 s → a few ms).
- The distribution of integer powers is exact algebra but not IEEE-equivalent at the extremes, within the symbolic-equivalence
  contract: `(a * b) ** 2` with `a = 1e200`, `b = 1e-200` is `1` on the source and `NaN` after distribution.
- `1 * s`, `s / 1` and `s ** 1` left by a normalization under a non-inert (but not observable) operand are finished in the same call.
- `PowerByZeroOrOne` finishes the reciprocal it builds (`(x ** -2) ** -2` gives `x ** 4` in one call). Internal switches
  `MultiplicativeFlattenDisabled`, `MultiplicativeCancellationDisabled`, `PowerFactoringDisabled`, `QuotientFactoringDisabled`
  (audits and tests).
  `docs/expressions/SimplifierFlatten.md` §37.

### Fixed — `omy.Utils` (`ExpressionSimplifier` finishing of factored coefficients, mission SIGN-P3)
- A binary factoring whose two coefficients are products sharing a further factor extracts that factor in the same call instead of
  leaving it to the next one: `2 * (z * (1 + x)) - 2 * (z * x)` gives `2 * z` (was `2 * ((0 - (z * x)) + (z * (1 + x)))`, then `2 * z`
  at the next call), `(2 * (y * (a + b))) + (2 * (y * (c + d)))` gives `2 * (y * (a + (b + (c + d))))`. The extraction runs the
  factoring rule the next call ran, on the prepared coefficients (same comparisons and priority, same construction), at most four
  nested levels, for coefficient pairs of at most 32 nodes, every node counted (the arguments of static runtime calls included; any other
  composite node refuses the pair); larger pairs keep the previous two-call behaviour. Traced as a treatment of its own, charged on the
  structural and transformation budgets, its depth isolated per independent simplification (review of #737).
- Built-in simplifier only, inert operands only, `short`/`int`/`long`/`float`/`double` (never `decimal`); pairs of opposite sum
  factors stay with the F3 merge; operations that can reach user code keep the previous result. The results are the fixed points the
  previous engine reached at its second (or later) call, with the same values. `docs/expressions/SimplifierFlatten.md` §34.

### Fixed — `omy.Utils` (`ExpressionSimplifier` factoring of opposite coefficients, mission SIGN-P1)
- A sum of two products whose direct coefficients are exact opposites is factored whatever the placement of the sign:
  `(-2 * x) + 2 * (1 + x)` gives `2` (was left unfactored), as `-(2 * x) + 2 * (1 + x)` and `2 * (1 + x) - 2 * x` already did;
  `(-2 * (x + y)) + 2 * (x + z)` gives `2 * ((0 - y) + z)`. The construction is the one of the historical difference, with its
  finishing (and its limits: a factored difference whose coefficient keeps a common factor still needs a second call, as before).
- Same admitted domain as the dual convention (`short`, `int`, `long` with `|c| > 1` and not minimal, finite `float`/`double` other
  than `±0` and `±1`, ordinary unchecked products), built-in simplifier only, inert operands only; a common factor, a cancellation and
  the merge of opposite sum factors keep their priority. Operations that can reach user code keep the previous result. Values are
  those of the historical difference (exact on the integers, the reassociation latitude of the symbolic-equivalence contract on
  floating-point types). `docs/expressions/SimplifierFlatten.md` §33.
### Fixed — `omy.Utils` (`ExpressionSimplifier` algebraic decisions on opaque constants, mission OCE-I)
- The algebraic decisions of a simplification (factor probes of the additive and subtractive merges and cancellations, the
  negated addition, the power bases, the trigonometric identities) compare opaque constant values by reference and no longer call
  their `Equals` or `GetHashCode`: two objects equal by a business equality are no longer merged, cancelled or factored as one value
  (`m1.Value - m2.Value` was simplified to `0`; 42 wrong cases of 207 in the audit matrix, 0 now). Native numbers keep the exact
  numeric model, `string`/`bool`/`char`/enumeration values their value equality; boxed primitives and `decimal` stay compared by
  reference (a missed merge, never a wrong one). A node whose metadata is a reflection object foreign to the runtime is never equal
  to another one in these decisions.
- A simplification no longer calls user `Equals`/`GetHashCode` of constants (43,343 calls → 0 over the 171 scenarios of mission DUAL),
  so their exceptions no longer propagate from it; the guard of the dual convention no longer counts such a value (it keeps
  conversions, foreign reflection objects, extension and unknown nodes), and the opaque chains `e`, `o`, `r`, `z` become polynomial
  (`z16`: 1,112,689 → 3,110 visits, the cost of its known-safe control).
- `ExpressionComparer` is unchanged: its public equality and hash, and its preliminary simplification, keep the historical relation
  and calls. The operation policy is internal (`ExpressionComparisonPolicy`), selected per public operation and restored after an
  exception or a refusal. `docs/expressions/SimplifierFlatten.md` §31.

### Changed — `omy.Utils` (`ExpressionSimplifier` dual sign convention, mission DUAL)
- In a sum simplified by the built-in `ExpressionSimplifier`, the sign of a subtracted product with an admitted direct coefficient
  is carried by the coefficient: `a - 2 * x` gives `a + (-2 * x)` (was `a + (0 - (2 * x))`), `a - (-2 * x)` gives `a + (2 * x)`
  (was `a + (0 - (-2 * x))`), and `a + (-2 * x)` and `a + -(2 * x)` give the same tree. Admitted: `short`, `int`, `long`
  (`|c| > 1`, not the minimal value), `float` and `double` (finite, not `±0`, not `±1`), ordinary unchecked products only; terms
  without such a coefficient (`a - x`, `a - x / y`), `decimal`, unsigned, nullable, checked, custom-operator and observable terms keep
  their form. The convention commutes with the inversion of a group, so association-equivalent sources keep one structure (`signs`:
  distinct forms 52 → 28, 0 association-dependent placement with bound parameters, as before).
- The terms of a canonical sum are ordered by the magnitude of their coefficient, as the subtracted form was: `x0/q - 2*x1 - 3*x2 -
  …` keeps its order and its cost.
- An operation whose input holds a constant whose comparison may call user code (a type overriding `Equals` or `GetHashCode`, a
  record, a structure other than a primitive, a numeric-like or convertible reference type, a reflection object that is not the runtime's) keeps the historical additive canonicalization, nested and re-entrant operations
  included: the calls the simplifier makes to that code (number, order, receiver, argument, answer, exception) are those of the
  previous version. Opposite products of one factor cancel whatever the placement of their sign (`5*w - 2*(x/y) + 2*(x/y)` gives
  `5 * w`).
- A negation built around a sum is flattened when the convention would add one of its terms (`(-q) - (2*z - (-2*y))` now gives the
  flat sum every other association gives), and `u + -(c * v)` with `u` a product with a coefficient is rebuilt as `u + ((-c) * v)`,
  so a refused chain of subtracted factored products (`q - 2*(x1 + z) - 2*(x2 + z) - …`) is still factored in one call.
- Unchanged: a lone negation keeps its node (`-(2 * x)`, `-(-2 * x)`, C2 is not part of the engine), a derived simplifier keeps the
  historical canonicalization, values, types, exceptions and evaluation order. Multi-pass cases 94 → 92 free / 92 → 90 bound, no
  new anomaly. `docs/expressions/SimplifierFlatten.md` §29.

### Added — `omy.Utils` (`ExpressionSimplifier` `NaN` fold policy, mission NAN)
- `ExpressionSimplifierOptions.NaNFoldingMode` and `ExpressionNaNFoldingMode` (`Conservative` default, `Mathematical`,
  `Aggressive`): a fourth policy axis read by the `NaN` fold alone. `Mathematical` drops admissible deterministic functions that
  may throw (their own exceptions only); `Aggressive` drops every evaluation a `NaN` absorbs, side effects and exceptions included,
  by explicit choice of the user. The other rules keep their admission; `AggressiveSimplification` keeps its contract.
  `docs/expressions/SimplificationPolicies.md` §18.

### Fixed — `omy.Utils` (`ExpressionSimplifier` recognition, authorization and finalization of the `NaN` fold, mission NAN)
- One authorization (`CanAbsorbIntoNaN`) for every place that folds a `NaN`: the default folds every operand whose evaluation may
  be discarded under the policy (`x ^ y`, total trusted functions, widening conversions, clock reads, local blocks), not only the
  historical whitelist.
- The fold also runs on the nodes the finalization keeps (a `NaN * x` a rule transformed and wrapped, gen#3391) and inside the
  additive and multiplicative canonicalizations, on explicit `NaN` terms and on the `NaN` an aggregation of constants produces
  (a reassociation such as `NaN - (10 + R)`, gen#983, which needed five calls). Kept terms keep their order and exceptions.
- Refusals are records of the operation's metadata table owned by the deciding instance, instead of being inferred from the
  presence of a `NaN` node; nested refusals stay linear.
- Review of #730: the behavior analysis classifies what a method-bearing node does besides its method (a lifted conversion that
  unwraps a `null` throws a runtime exception; a user `AndAlso`/`OrElse` is unknown code), so neither the ordinary permissions nor
  the mathematical derogation drop a preserved unwrapping exception; refusal records are keyed by node and instance and used only
  for the node's own operands; the whitelist fast path is bounded (64 visits) before the charged analysis; the `effects` campaign
  checks the aggressive mode against a structural oracle and keeps the strict check for the other modes.
- A prepared `NaN` operation is folded before its rules (built-in type), so no rule distributes the `NaN` into a node it does not
  finish (`(x / y) / (0 / 0)` gave `x / (NaN * y)`).
- Effect on the S5 corpus: multi-pass cases 179 → 95 (free) / 177 → 93 (bound), none of the remaining ones holds a `NaN`; gen#983
  and gen#3391 (dual convention) are fixed points after one call; no new anomaly, cycle, association-dependent placement or effect
  difference; six first results now give `NaN`, the source's value, where a zero identity (`0 ^ t`, `t * 0`) hid it. `docs/expressions/SimplifierFlatten.md` §28.

### Fixed — `omy.Utils` (`ExpressionSimplifier` recognition of opposite sum factors, F3)
- Two products of the same other factors whose single sum factors are opposite merge their coefficients in one canonicalization:
  `(4 * (y - x)) + (2 * (x - y))` gives `2 * ((0 - x) + y)`, `2*(x - y) + 2*(y - x)` gives `0`, `a*(x - y) + 2*a*(y - x)` gives
  `a * ((0 - x) + y)`. The three shapes F2 left unmerged between levels (`((q - t) - t) + t`, `(q - (t + t)) + t`,
  `(q + t) - (t + t)` with `t = 2*(x - y)`) now give the structure of `q - t`.
- Domain: `int`, `long`, `float`, `double`; a product of ordinary multiplications holding one sum (at most 16 terms, one finite
  constant, no `NaN`) and at most one numeric coefficient; inert terms only; groups holding both orientations only. The comparer,
  the factor probe and every equality are unchanged (an opposition is never an equality), and nothing merges inside the comparer's
  own simplifications. Values, exceptions, evaluation order and types are unchanged; one first result of the S5 corpus changes
  (gen#2758, now `x*(x - 1) + x*(1 - x)` cancels), no new multi-pass case, cycle or association-dependent placement.
  `docs/expressions/SimplifierFlatten.md` §27.
- The groups are indexed by an orientation-independent signature of their sum, so the result no longer depends on the order past
  eight logical factors, and a sum holding two free parameters of one type with the same sign (tied canonical keys, L-3) keeps its
  group, so no merge depends on which writing a level met first (review, §27.16).
- Known limits (§27.15): a merge leaving a sum alone (`2*(x - y) + 3*(y - x)`) keeps its terms; tied free parameters keep the group; `q + (t - (t + t))` keeps the
  negative coefficient the binary factoring folds (`q + (-2 * ((0 - y) + x))`, as before); products of two sum factors, quotients
  and powers of sums are not recognized.

### Fixed — `omy.Utils` (`ExpressionSimplifier` consistency of factoring finalization and orientation, K/N/F)
- **K.** The coefficient of a binary factoring whose terms are all added (`a*s + b*s + c*s`, `2*(b + z) + 2*(c + z)`) is
  canonicalized, with its common factors, when it holds at most 16 atomic terms (parameters, constants, small products and
  quotients of them): `(u + v) * (((a + b) + c) + d)` and `2 * ((b + z) + (c + z))` needed a second call, they are now built at
  once. Past the bound, or with a term holding a sum, a call or a negation, the historical node is kept, so the work added per
  factoring stays constant.
- **N.** The negation of a sum holding a subtracted term is the canonical sum of the opposite terms, in the finalization of a
  `Negate` node and at every rule that builds a negation without transforming it: `(-q) - (d - 2*c)`, `-(x - y)`, `-1 * (x - y)`
  and `(x - y) * -1` give flat sums whatever their association; `-(x + y)` stays.
- **F.** A numeric factor is always extracted as its magnitude by the binary and the global factorings, and a factored product of
  a sum holding both signs carries its sign in the sum: `(-2*x) - (-2*y)` and `(-2*x) + (2*y)` both give `2 * ((0 - x) + y)`,
  `-2*x + -2*y` gives `-(2 * (x + y))` (was `-2 * (x + y)`), `a - ((2*c) + (-2*d))` gives `a + (2 * ((0 - c) + d))`.
- Effect: the 23 association-dependent placements of the `signs` campaign (bound parameters) disappear; multi-pass cases of the
  convergence corpus 188 → 175 (free) / 173 (bound); no new bound cycle; four new free-parameter ties (L-3). Values, exceptions,
  evaluation order and types are unchanged; inert terms only. Replayed with the experimental dual convention, the ten acceptance
  placements of §25.12 give one structure. `docs/expressions/SimplifierFlatten.md` §26.
- Known limits (§26.12, §26.13): a subtracted group of identical mixed-sum products that a level orients and a later level meets
  again added stays unmerged (`((q - t) - t) + t` with `t = 2*(x - y)`, merged on 1.x; fixed by F3, §27); four inputs of the S5 corpus alternate with
  free parameters (tied canonical keys, L-3), stable once bound; the targeted shapes cost up to +45 % (one call that is the fixed
  point against two calls before).

### Documentation — `omy.Utils` (`ExpressionSimplifier` partial sign normalization V1b + C1 audit)
- The sign normalization V1b + C1 (`x - (-2 * y)` to `x + (2 * y)`, `-(-2 * x)` to `2 * x`) was implemented and measured
  (`docs/expressions/SimplifierFlatten.md` §25). It is exact and keeps convergence (209 first results changed, no new multi-pass
  case or cycle), but it is not shipped: a partial normalization does not commute with the inversion of a subtracted group, so
  the structure of the result would depend on the association of the source
  (`(a - ((b/e) - (c * -6.5))) + d` and `((a - (b/e)) + (c * -6.5)) + d`), and the grouped quotient chains would stop giving the
  level by level result. The simplifier is unchanged.
- New permanent characterizations of the association independence of `master` (`ExpressionSimplifierSignEquivarianceTests`) and
  an audit campaign `signs` with the `S5_SIGN_VARIANT` switch in the S5 harness (a variant that the checkout cannot activate fails the run; non-finite values are compared before any tolerance). Ten placements that the dual convention still makes association dependent are pinned as acceptance cases. A complete, equivariant normalization (the sign
  carried by the coefficient) is recommended as a separate change.

### Fixed — `omy.Utils` (`ExpressionSimplifier` multiplicative DAG resource bounds)
- A product node shared by its own operands (`s = s * s`, n + 1 distinct products, 2^(n+1) - 1 occurrences) no longer makes the
  factorable test of the global factoring walk every occurrence: past 64 product occurrences a term is decided over its distinct
  product nodes, with the decision of the previous version for every tree and every term within the shared-revisit allowance,
  and a refusal beyond it (the term is then simplified level by level, as a shared additive sub-chain already was). The boundary
  finishing of refused chains (M1, M4, mission B) is therefore linear in the distinct nodes of what it tests, with or without
  budgets; the multiplicative factor collection is counted by the structural budget.
- Behavior: every result and every exception of the S5 convergence, termination, differential and effect corpora, of the 304
  complexity points and of 151 multiplicative DAG cases is unchanged; the minimal structural budget of long integral products
  grows (up to +44 % on the measured cases, the collection now counted). See `docs/expressions/SimplifierFlatten.md` §24.
### Fixed — `omy.Utils` (`ExpressionSimplifier` binary factorings of refused chains, mission B)
- A refused sum whose last canonicalization builds a pair or a group that the binary factoring rules (`AdditionOfEqualsElements`,
  `SubstractionOfEqualsElements`) only factored on the next call is now finished in the same call: `(y / w) + ((-2 * x) +
  (x * (2 + z)))` gives `(y / w) + (z * x)`, `((x + z/z) + z/z) + y*(z/z)` gives `x + ((2 + y) * (z / z))`, and
  `(0 - (x / z)) - (x / z)` gives `0 - (2 * (x / z))`. At the boundary of the chain only, the deepest such node is transformed
  again exactly as the next call transformed it, then the levels above it; nothing is admitted to the global factoring (a sum or
  a quotient stays a factor of the binary rules), pinned terms (observable calls, integral divisions by a parameter) are never
  merged, and `NaN`, infinite and negative-zero coefficients, opaque nodes, impersonating reflection objects, large candidates and
  the comparer's own simplifications are left as before.
- Behavior change: every changed first result of the S5 convergence, termination, differential and effect corpora (40, 4, 7 and 3
  cases) is the second call of the previous version; cases needing two calls 219 → 188 (bound 215 → 188), no new multi-pass case,
  no new cycle, no comparer violation. Values, exceptions and evaluation logs are unchanged; one `float` sample takes the S3
  latitude the next call already took. See `docs/expressions/SimplifierFlatten.md` §23.

### Fixed — `omy.Utils` (`ExpressionSimplifier` factorable suffixes of refused chains, M4)
- A sum the factorable admission refuses for a quotient (or another term outside the family) whose canonical result ends with
  factorable terms now has that suffix factored in the same call, as the next call factored it:
  `(-2 * (y / 1)) - ((x / (y / 0)) + (-1 * (2 * z)))` gives `(0 - (x / (y / 0))) + (2 * ((0 - y) + z))` at once, and
  `(a*x + x/b) + a*y` gives `(x / b) + (a * (x + y))`. The suffix is found at the boundary of the chain only, admitted by the
  factorable family itself (quotients, pinned terms and non-inert calls never become factors), and the prefix levels are run
  again on top of it; refused chains without such a suffix keep their historical result.
- Behavior change: every changed first result of the S5 convergence, termination, differential and effect corpora (1, 1, 2
  and 22 cases) is the second call of the previous version and a fixed point; cases needing two calls 193 → 192 (bound
  191 → 190), no new multi-pass case, no new cycle. Values, exceptions and evaluation logs are unchanged; two `float` samples
  near `3E+38` take the reassociation latitude the next call already took. See `docs/expressions/SimplifierFlatten.md` §22.

### Fixed — `omy.Utils` (`ExpressionSimplifier` level and whole-chain factoring agree, C3c)
- A chain the factorable admission refuses on its raw shape (a constant pair, the negation of a constant, a product by `1`, a
  negated sum) is now factored in the same call when its level by level result is a factorable chain, exactly as the next call
  factored it: `((2 - 10) - z) - x*z` gives `-8 + (0 - (z * (1 + x)))` at once. The result is tested at the boundary of the chain
  only (`ExpressionTransformer.FinishRefusedChain`), once, with the admission tests of the factorable family: no admission is
  widened, and a result holding a quotient, a non-inert call or a non-finite constant is unchanged.
- The global factoring compares coefficients by magnitude: `2*x - 2*y`, `2*x + (-2)*y` and `x - (y - (x - y))` give one tree,
  `2 * ((0 - y) + x)`. A group whose terms share one negative value keeps `-2 * (x + y)`; no sign normalization of the
  reconstruction changes.
- The coefficient of a binary factoring made of two single terms is canonical (`z*x + z` gives `z * (1 + x)` instead of
  `z * (x + 1)`); longer coefficients keep the historical node (no quadratic growth).
- Behavior change: 40 of 70,515 first-pass results of the S5 convergence corpus change. Cases needing two calls: 213 → 189
  (bound parameters 210 → 187), cycles unchanged (no bound cycle); one case (a refused chain with a quotient) needs one call
  more. Values, exceptions, evaluation logs and types are unchanged; the 150 complexity points keep their visit counts. See
  `docs/expressions/SimplifierFlatten.md` §21.

### Documentation — `omy.Utils` (`ExpressionSimplifier` additive sign audit)
- Audit of the placement of the sign of additive terms (`docs/expressions/SimplifierFlatten.md` §20): the term analysis already
  combines signed coefficients across physical forms. Six normalizations of the reconstruction were measured; each exposes the
  gap between level and whole-chain factoring (fixed@2 213 → 216 to 227), so none is shipped and the simplifier is unchanged.
  New permanent reproducers (`ExpressionSimplifierAdditiveSignTests`, the `gen#1594`/`gen#2973` residues) and four audit
  families (`altsign`, `negcoef`, `negprodsum`, `sharedneg`).
### Fixed — `omy.Utils` (`ExpressionSimplifier` constant negations, S5A-05 PR B)
- An ordinary negation of a numeric constant is folded into the constant the node computes, wherever it appears (alone, in a
  sum, a product, or built by a rule): `-(2)` gives `-2`, `-(-0.0)` gives `0.0`, `-int.MinValue` gives `int.MinValue`. The fold
  is exact bit for bit (signed zeros, infinities, NaN payloads, subnormals, decimal scale) and keeps the type. Lifted, checked
  and user-defined negations keep their node.
- Behavior change: 180 of 70,495 first-pass results of the S5 convergence corpus change (21 sources holding `-(c)` are simplified
  where they were already fixed points). Three cases need more calls because the folded negation no longer hides a
  pre-existing residue. Comparer, values, exceptions and evaluation logs are unchanged. Absorbing a negation into a negative
  coefficient (`-(-2 * x)`) was measured and deferred. See `docs/expressions/SimplifierFlatten.md` §19.
### Fixed — `omy.Utils` (`ExpressionSimplifier` finalization of rebuilt forms, S5A-05)
- A reassociation `t - (a + b)` or `t - (a - b)` over operands holding a call or an infinite constant no longer returns its
  rebuilt difference as built: it is finalized by the additive canonicalization in the same call (a difference with a `NaN`
  term is still left to the policy-dependent `NaN` fold). A product added twice with a symbolic coefficient gives its canonical
  form at once (`x*(y - 1) + x*(y - 1)` gives `2 * (x * (-1 + y))` instead of `(-1 + y) * (x + x)`).
- Behavior change: 118 of 70,495 first-pass results of the S5 convergence corpus change, each to the fixed point the base
  reached after more calls. Cases needing several calls: 303 → 217; cycles: 75 → 51, and 26 → 0 with bound parameters (every
  remaining cycle is a free-parameter tie of the canonical order). Values, exceptions, evaluation logs and types are unchanged;
  the rule plan is unchanged; derived simplifiers keep the historical nodes. See `docs/expressions/SimplifierFlatten.md` §18.

### Fixed — `omy.Utils` (`ExpressionSimplifier` double negations, S5A-10)
- `ExpressionSimplifier` removes an ordinary double negation in one call: `-(-x)` gives `x`, `-(-(x + y))` gives `x + y`, and
  the negations its own rules build no longer leave `-(-t)` behind (`(-x) * (-y)` gives `x * y` instead of `-(-(x * y))`,
  `(-x) / (-y)` gives `x / y`, `(0 - x) * -1` gives `x`). The finalization of a `Negate` node and every negation a rule creates
  share the sign model the additive canonicalization already applied to the terms of a sum. Only predefined, non-lifted,
  unchecked negations are removed (`double`, `float`, `int`, `long`, `short`, `decimal`): `NegateChecked`, lifted nullable
  negations, user-defined or impersonated operators and a conversion between the two negations keep every node. The result is
  exact on every value (signed zeros, infinities, NaN payloads, `int.MinValue`), keeps the type, and the operand is still
  evaluated exactly once, so the change applies under every simplification policy.
- Behavior change: first-pass forms that held a double negation change (238 of 70,495 cases of the S5 convergence corpus, 128
  of 66,270 of the termination corpus); a few downstream forms change with them, each equal to the result of the same source
  without its double negations. The comparer identifies `-(-x)` with `x`. Cases fixed after two calls: 272 → 273; cycles
  unchanged (75). The local-rule alternative (272 → 423 and three comparer-invariant violations) was measured and rejected. The
  nested negated differences `-(-(-(x0 - x1) - x2) …)` cost 11,334 transformation visits at 120 terms instead of 408,863.
  See `docs/expressions/SimplifierFlatten.md` §17.

### Fixed — `omy.Utils` (`ExpressionOptimiser` safety audit, A10-C)
- `ExpressionOptimiser` no longer applies identities that change the behavior of a tree: `F() * 0` keeps the call (an
  integral product by zero is folded only when the dropped operand is proven discardable; lifted, floating-point and
  decimal products by zero are kept), custom operator and conversion methods are never removed by `x + 0`, `x * 1`,
  `x / 1`, `-(-x)` or an identity conversion, `x + 0.0` keeps `-0.0` (only `x + (-0.0)` and `x - 0.0` are removed for
  floating point), decimal identities are no longer applied (a constant such as `1.0000000000000000000000000001m` was read as
  one through `double`, and `x + 0.00m` changed the scale), and an enumeration operator by zero no longer throws
  `InvalidCastException` while optimising.
- The optimised tree always has the source type: `bool?` short circuits no longer return a `bool` constant (the enclosing
  lambda threw), a constant conditional with an explicit `void` or reference type keeps its node, `Block(7, Empty())` stays
  `void`, explicitly typed blocks keep their type, a block holding only a label is not unwrapped, and a constant conditional
  whose discarded branch defines a label targeted by a jump is kept.
- Extension nodes are passed through without any call into them (`Accept`, `VisitChildren`, `Reduce`, …), dynamic operations
  are kept instead of being reduced to call-site invocations, and quoted expressions are no longer rewritten.
- `ExpressionEffectAnalysis` no longer reads the `Type` of an extension operand of a conversion, `TypeAs` or field access
  (ETC R4); every classification result is unchanged.

### Added — `omy.Utils` (`ExpressionOptimiser` resource limits)
- `ExpressionOptimiser(ExpressionResourceLimits)` and `ExpressionOptimiser.ResourceLimits`: each optimisation is an operation
  of the shared expression resource session (input validated against depth and node limits, one structural visit per node,
  binding, initializer, switch case and catch block, stack guard), so a hostile input ends with an
  `ExpressionResourceLimitException` instead of a stack overflow. The parameterless constructor uses
  `ExpressionResourceLimits.Default` (depth 512, 50,000 logical nodes): pass `ExpressionResourceLimits.Unlimited` for trusted,
  larger trees. See `docs/expressions/ExpressionOptimiser.md`.

### Changed — `omy.Utils.Parser` (compact look-ahead cache)
- The per-parse `ParserLookaheadCache` stores the same entries in less memory: keys are packed into 64 bits (rule name
  replaced by an index into a per-cache table), values keep only the kind, the expected-token-name collection and the
  index of a token snapshot shared by the entries of one input position, and unusual keys or values are kept unchanged in
  an overflow dictionary. The cache drops by 9–42 % on the measured grammars, the live peak of a parse by up to 32 %
  (CSyntax 5,000-term sum: 56.0 MB → 43.6 MB of parse-scoped memory) and parse allocations by 1–6 %.
- No behavior change: trees, tokens, diagnostics, action order and count, probes executed, cached results (same kind,
  token strings and expected-name collection instances, first value kept) and every S-06 counter, including
  `RetainedStates` charges and refusals (kind, limit, observed value, offset), are identical on 161 compared
  configurations.

### Changed — `omy.Utils.Parser` (compact parser state registry)
- The per-parse `ParserStateRegistry` stores the same entries in less memory: visited states are grouped per (rule,
  position, precedence) with one bit per alternative, continuations are one flat set of (invocation, continuation)
  pairs instead of one set per invocation, and a memoized invocation keeps its result inline instead of in a list. The
  registry part of the live peak of a parse drops by 30–81 % on the measured grammars (CSyntax 5,000-term sum: 98 MB →
  56 MB including the unchanged look-ahead cache) and parse allocations by 2–11 %.
- No behavior change: trees, tokens, diagnostics, action order and count, memoization (including restored execution-state
  snapshots) and every S-06 counter are identical, including `RetainedStates` charges and refusals (kind, limit, observed
  value, offset), on 98 compared configurations. The write-only metadata is still recorded and charged; not recording it
  would change the `MaxRetainedStates` accounting and is left to a separate proposal
  (`docs/parser/ParserResourceSafety.md`, section 9).

### Fixed — `omy.Utils.Parser` (engine reuse: retained memory and lexer enumeration state)
- A long-lived `CompiledGrammar` (generated static `Grammar`, CSyntax/VBSyntax shared grammars) no longer keeps the last
  input text alive after `Tokenize` / `Parse`, nor the emptied collection capacity of its last parse (about 250 MB after
  a 400,000-token parse, until the next call). A `LexerEngine` releases its input when an enumeration completes or is
  disposed.
- A reused `ParserEngine` shrinks its per-parse collections after a parse that retained more than 1,024 entries in one of
  them, instead of keeping the capacity of its largest parse forever (119 MB after a 200,000-token parse); smaller
  parses keep their capacity, so sequential reuse is not slowed down.
- The mode stack and the pending `more` text of `LexerEngine.Tokenize` belong to each enumeration: two enumerations of
  one engine interleaved on a thread no longer corrupt each other (`ab` lexed during `abab` produced `ERROR:b`).
  Concurrent use of one engine from several threads is still unsupported; `CompiledGrammar` remains safe for it.
- The engine pool studied after #709 is abandoned: fresh engines per call are kept (see
  `docs/parser/RuntimeStateOwnership.md`).

### Fixed — `omy.Utils.Expressions.VBSyntax` (symmetric numeric promotion and real division)
- **Behavior change: compiled types and values change for mixed numeric expressions and `/`.** Binary arithmetic used
  to convert the right operand to the left operand's type: `10 - x` with a `Double` `x` truncated `x` to `Int32`
  (`10 - 2.5` gave `8`), `Int16 + Double` was an `Int16` addition, a nullable right operand lost its nullability, and an
  equality whose left operand is not assignable converted the right operand too (`2 = 2.5` was `True`). Both operands are
  now promoted, symmetrically, to the type of higher rank in `Byte < Int16 < Int32 < Int64 < Single < Double`, for
  `+`, `-`, `*`, `Mod` and the comparisons `=`, `<>`, `<`, `<=`, `>`, `>=` (mixed-type comparisons used to throw).
  Promotion to `Single` / `Double` can lose integer precision for large `Int32` / `Int64` values.
- `/` is now a real division with a `Double` result for the promoted types (`3 / 4` is `0.75`; it was the integer
  division `0`; `7 * 5 / 2 * 3` is `52.5`, it was `51`).
- `Byte` arithmetic, which used to throw (LINQ has no `Byte` operators), is computed and returned in `Int32`, like C#
  (`Byte + Byte` with `250` and `10` is the `Int32` `260`, not wrapped to a `Byte`); `Byte` mixed with a higher rank
  takes that rank (`Byte + Int16` is `Int16`). Nullable operands lift the whole operation to the nullable common type.
- `SByte`, `UInt16`, `UInt32`, `UInt64` and `Decimal` are not ranked: same-type operations are unchanged, but mixing one
  of them with another numeric type now throws `NotSupportedException` (previously the right operand was converted to
  the left type, for example `Decimal + Int32` worked while `Int32 + Decimal` truncated the decimal).
- Unary operators, shifts, `^`, literal typing and the operator associativity of #713 are unchanged; CSyntax is unchanged.

### Fixed — `omy.Utils.Expressions.VBSyntax`, `omy.Utils.Expressions.CSyntax` (binary operator chains, issue #711)
- **Behavior change: compiled values change for affected expressions.** A binary operator chain of three or more
  operands (`a op b op c ...`) was grouped from the right: `x - 10 - 1` compiled to `x - (10 - 1)`, `x / 100 / 2` to
  `x / (100 / 2)`, `x * 2 / 4 * 3` to `x * ((2 * 4) / 3)` (VBSyntax) or `x * ((2 / 4) * 3)` (CSyntax). VBSyntax could
  also apply the first operator of a chain to a later pair: `(x + 1) * (x - 1) / 2` compiled to
  `(x + 1) * ((x - 1) * 2)`. Both compilers now fold chains left-associatively with each operator taken from the parse
  tree between its two operands; `^` (VBSyntax) and `**` (CSyntax) stay right-associative. Affected levels: logical
  (`OrElse`/`Or`/`Xor`, `AndAlso`/`And`, `||`, `&&`), equality, relational, shift, additive, multiplicative and
  power (unchanged results for power).
- The cause was in the compilers: the synthetic quantifier, repetition and operator-group nodes of a rule
  `R : O (op O)*` carry the rule's name, so the rule's handler ran on them and folded partial chains; VBSyntax then
  picked operators by searching the node's source text. Synthetic nodes now only pass their operands up, and the rule
  node folds all operands with the operator tokens of the chain, never entering its operands. A chain whose operators do
  not match its operands now throws `InvalidOperationException` instead of silently applying a default operator.
- VBSyntax `Not` and unary `-` are read from the parse tree too: an identifier or literal starting with `Not` (for
  example `Nothing` or a symbol named `notes`) is no longer negated.
- No public API change; `ParseTreeCompiler` and the grammars are unchanged.

### Fixed — `omy.Utils.Parser` (concurrent use of a shared `CompiledGrammar`, issue #709)
- **Behavior change under concurrency only.** `CompiledGrammar.Parse` and `CompiledGrammar.Tokenize` no longer share one
  `LexerEngine` / `ParserEngine` pair between calls: every call runs on private engines built over grammar-invariant
  tables (keyword tries, candidate rules, scheduling shapes) that the grammar prepares once and never mutates. Concurrent
  calls on one shared instance previously returned silently corrupted trees and token lists, threw
  `InvalidOperationException`, `NullReferenceException`, `IndexOutOfRangeException` and others, and could leave the shared
  grammar permanently corrupted; they now return exactly what sequential calls return. This fixes the CSyntax/VBSyntax
  front ends (`CSyntaxTokenParser`, `VBSyntaxTokenParser` and the expression compilers built on them) and every generated
  static `Grammar` / `Parse` / `Tokenize` facade, which share one grammar per class. Sequential results (tokens, trees,
  spans, error nodes, refusals and resource counters) are unchanged.
- The guarantee covers `ParserRuntimeFeaturePolicy.Default` and policies whose components are stateless or thread-safe.
  Policy components are not cloned: a component with mutable state (for example `StackParserRuleInvocationFrameManager`,
  a recording observer or a policy bound to a generated execution context) remains caller-owned. Directly constructed
  `LexerEngine` and `ParserEngine` instances remain non-thread-safe. No lock, thread-local engine or pool is used, and
  every operation keeps its own S-06 resource budget.
- No public signature changed. Measured cost (Windows Release, CSyntax): tokenization unchanged; parsing allocates
  12–19 % more and is 3–20 % slower per call, because each fresh engine regrows its registry and look-ahead collections
  that a reused engine kept at capacity; concurrent throughput on one shared grammar matches one grammar per thread on
  the base within 3–16 %. See `docs/parser/ParserResourceSafety.md` section 7.

### Security — `omy.Utils.Parser` (parser resource safety, S-06: ETC-16 / ETC-18)
- **Behavior change.** Every tokenization, parse and parse-tree compilation now runs under `ParserResourceLimits` (input
  characters 1,000,000; tokens 500,000; lexer steps 50,000,000; lexer depth 4,000; parse depth 4,000; parser steps
  10,000,000; constructed nodes 5,000,000; retained states 5,000,000) and an always-on execution-stack guard. An excess
  ends the operation with the new `ParserResourceLimitException` (`Kind`, `Phase`, `Limit`, `Observed`, `Offset`; no
  input text) instead of a process-terminating stack overflow or unbounded work. A refusal is never a syntax error and
  never an `ErrorNode`; inputs within the limits keep their tokens, trees, spans and diagnostics. This also covers the
  CSyntax/VBSyntax front ends (`Utils.Expressions.CSyntax`, `Utils.Expressions.VBSyntax`), generated grammars and
  `Antlr4GrammarConverter`, which use the defaults.
- New public API (additive): `ParserResourceLimits` (`Default`, `Unlimited`), `ParserResourceLimitException`,
  `ParserResourceLimitKind`, `ParserResourcePhase`; constructors `LexerEngine(definition, policy, limits)`,
  `ParserEngine(definition, policy, limits)`, `CompiledGrammar(definition, policy, limits)` and a `ResourceLimits`
  property on the three types. Existing constructors are unchanged and use the defaults. Trusted callers needing larger
  inputs pass explicit limits, e.g. `new CompiledGrammar(XGrammar.Build(), policy, ParserResourceLimits.Unlimited)`.
- Tokens supplied directly to `ParserEngine.Parse(IEnumerable<Token>)` are bounded by `MaxTokens` too (every received token, any channel; lazy sequences are counted while enumerated and never fully materialized first).
- Small stacks: a controlled refusal is guaranteed, successful parsing is not (on a 256 KiB thread even `(x0)` is refused); parse on threads of at least 1 MiB.
- Each operation owns a private budget; backtracking never refunds consumed work; registry, memo and look-ahead entries
  are charged before insertion and an exhausted budget refuses the whole parse. Registry state is now released when each
  parse ends (it previously stayed alive until the next parse on the same engine).
- `ParseTreeNavigator.Descendants()` uses an explicit stack (same pre-order) and `ParseTreeCompiler` checks the stack.
- Performance: measured, behavior-neutral allocation reductions (precomputed grammar-invariant scheduling shapes and lexer
  candidate rules, observer-free scheduler fast paths); CSyntax compilation of the historical 20,000-term input allocates
  3.61 GB instead of 5.86 GB, tokenization 174 MB instead of 682 MB.
- Pre-existing and fixed separately: the CSyntax/VBSyntax token parsers shared one non-thread-safe engine pair across
  threads (issue #709, see the entry above). See `docs/parser/ParserResourceSafety.md`.

### Changed — `omy.Utils` (expression simplifier: arithmetic exceptions deferred to evaluation, S5A-04)
- **Behavior change, every policy.** `ExpressionSimplifier.Simplify` (and `ExpressionComparer`, which simplifies first) no
  longer throws `DivideByZeroException` or `OverflowException` on a constant fold that would throw: an integral or `decimal`
  constant zero divisor, `int.MinValue / -1`, `long.MinValue / -1`, a `decimal` overflow of `+ - * /`. The fold declines and the
  failing operation stays in the tree (same operator, method, type and place), so it raises its exception when, and only if, it
  is evaluated; a branch, a short-circuit operand, a `??` operand, a switch body, a try or catch body, a filter or an uninvoked
  lambda that the source does not evaluate no longer makes simplification fail. Successful and IEEE-754 folds are unchanged, and
  exceptions of invalid usage, resource limits, user code and derived rules still propagate. No public signature or option
  changed. See `docs/releasing/MigrationTo2.0.md` ("arithmetic exceptions deferred to evaluation").
- Internals: `FoldConstants` catches exactly these two exceptions around its folder call; `DivideWithZeroOrOne` declines every
  zero divisor; `AdditionOfEqualsElements` and the commutation `Multiplication(e, t, c)` decline on a pair of constants (reached
  only by a declined fold); the redundant `OverflowException` handlers of the coefficient and aggregation helpers are removed, and
  `CanonicalizeFactoredCoefficient` no longer relies on a null-forgiving fold.
- Supersedes the "S5A-04 (open, documented)" entry below: `S5A04_EveryLazyContext_RaisesTheFoldExceptionWhileSimplifying` became
  `S5A04_EveryLazyContext_DefersTheFoldExceptionToEvaluation`.

### Fixed — `omy.Utils` (expression simplifier: S5 residual correctness audit)
- **S5A-02.** `ExpressionSimplifier` no longer throws `InvalidOperationException` on `double.Round(x, digits)`,
  `double.Round(x, mode)` and `double.Round(x, digits, mode)`: the `*ConversionMath` rules (`TransformCall`) rebuild a `double`
  call only with the very method it holds and keep the prepared call otherwise, instead of looking a method up by name and an
  all-`double` signature of the same arity. Every other matched overload keeps its result (checked for each public static
  `double` overload the rules match: method identity, argument types, values on midpoints, signed zero, NaN and infinities,
  argument evaluations, comparer and hash, derived simplifier).
- **S5A-11 (determinism).** The dispatch plan of the built-in simplifier (76 signature rules, an order that comes from the
  unspecified `Type.GetMethods` order and the compilation order of the partial files) is pinned rule for rule by
  `ExpressionSimplifierDispatchOrderTests`, with the priorities that decide a result (`log(x) + log(x)` gives `2 * Log(x)`), and
  the derived-simplifier order (own rules first). No production change: the order is the compatibility baseline.
- **S5A-04 (open, documented).** A throwing constant fold (integral zero divisor, `MinValue / -1`, decimal overflow) still raises
  its exception while simplifying, in every lazily evaluated context (conditional, `&&`, `||`, `??`, switch, try body, catch,
  filter, uninvoked lambda) and under every policy, which contradicts the "never move an exception to simplification time" rule of
  the policies; correcting it changes the public contract and is left to a separate, specified change. Pinned by
  `S5A04_EveryLazyContext_RaisesTheFoldExceptionWhileSimplifying`.
- The re-audit of every S5A finding on `master` `c509bdf6` (statuses, current reproducers, campaign baselines, the measured but
  deferred S5A-07 and S5A-10 experiments) is recorded in `Utils/TODO-2026-11-04-s5-simplifier-deep-audit.md`. The S5 audit
  harness `stability` campaign accepts `S5_AUDIT_BIND=1` to bind the free parameters of every case (free-parameter ties told apart
  from real cycles).

### Fixed — `omy.Utils` (expression simplifier: grouped quotient chains)
- **Performance.** The additive chains of `double` or `float` that subtract groups of quotients, right-associated
  (`1 - (x1/x0 - (x2/x0 - … - xn/x0))`), balanced (`1 - ((x1/x0 + x2/x0) + (x3/x0 + x4/x0))`) or with mixed signs, with shared
  or distinct denominators, are canonicalized once from their signed terms instead of level by level (new private admission
  family `IsGroupedLinearQuotientChain`): `3n + 2` transformation visits and no comparer simplification, where 24
  right-associated quotients took 811,813 visits and 1.5 s. The first-pass result is structurally identical to the historical
  one under every policy (pinned by tests against the built-in simplifier with the family switched off, and on 3,000 seeded
  grouped chains plus 185,000 historical differential cases). Only parameters, at most one constant, linear products and
  quotients of two parameters with unique numerators and denominators used nowhere else are admitted; every other chain, derived
  simplifiers and integral or decimal quotients keep the level by level path. See `docs/expressions/SimplifierFlatten.md` §16.
- The S5 audit harness `profile` reports the refusal causes per family and the rule candidacies per rule, and gains the families
  `subdivRD`, `subdivRF`, `subdivBM` and `subdivBF`.

### Fixed — `omy.Utils` (expression simplifier: trigonometric rule and quotient chains)
- **S5A-01.** `ExpressionSimplifier.AdditionOfCos2andSin2Number` no longer throws `NullReferenceException` on a sum of powers
  whose exponent is not a constant (`x^x + x^y`, `x^2 + x^y`, `sin(x)^y + cos(x)^2`): every shape is checked before any value
  is read, and the rule declines. `Simplify` and the comparer return a result where they threw (881 `terminate` and 971
  `converge` cases of the S5 campaigns).
- The trigonometric rules (the identity, the sin/cos, cos/sin and sin/tan quotients, the cos·tan and tan·cos products) accept a
  call only when it is exactly the public static `T F(T)` function of its own result type, with one argument, its provenance
  checked first; a homonym of another type or arity (a degree-based `Sin`, a two-argument overload) is no longer rewritten with
  the functions of `double` when a derived simplifier calls these protected rules directly (the public entry points already
  refused user calls).
- **Performance.** The additive chains of quotients of `double` or `float` parameters (`1 - x1/x0 - x2/x0 - … - xn/x0`, one or
  several denominators that are never terms, factors or numerators) are admitted by the linear chain family: 64 quotients take
  194 transformation visits and 0.16 ms instead of 373,830 visits and 2.4 s, with the same result (no first-pass difference
  on 170,000 differential cases). Integral and decimal quotient chains keep the level by level path; right-associated and
  balanced subtracted groups of quotients stay super-linear (documented limit). See `docs/expressions/SimplifierFlatten.md`
  §15.
- The S5 audit harness gains a `profile <family> <n>` command and the `subdiv*` families.

### Changed — `omy.Utils` (expression simplifier: stabilization of the rebuilt forms, mission C3d)
- **Behavior change (forms only).** For the built-in `ExpressionSimplifier`, one call now returns, in most cases, the tree a
  second call returned: the reassociation rules (`SubstractionWithAddition`, `SubstractionWithSubstraction`), the nested
  division rules (`DivisionOfDivision`) and the multiplication rules that commute or combine constants transform the nodes
  they rebuild from their prepared operands, when those operands are inert, finite arithmetic; the canonical sum writes an
  all-subtracted sum as a negation (`-x`, `-(a + b)`); the canonical product multiplies its inert constant factors and
  moves the negations out; the coefficient of a binary factoring that holds a subtraction or two constants is canonical (`x*y + (1 - x)*y` gives `y`); an unsigned
  subtracted constant is folded to its modular value (`p - 9ul` gives `18446744073709551607 + p`, the form the next call
  gave). Values, user calls, comparer work, policy decisions (including the `NaN` folds) and derived simplifiers are
  unchanged; decimal sums and products are never reassociated. On the S5 convergence corpus the one-pass fixed points go
  from 63,399 to 66,552 of 70,420 and the cycles from 100 to 54; on the 40,000-case differential corpus the non-idempotent
  results go from 6,190 to 782, with no value or exception difference. An integral zero divisor that only the second call
  proved is now proved by the first, which throws `DivideByZeroException` as the source's evaluation does. The simplifier
  is still not globally idempotent: see `docs/expressions/SimplifierFlatten.md` §14 for the residual families.
- The S5 audit harness gains a `stability` campaign (residue, responsible rule, family and reduced counterexample of every
  case one pass does not stabilize).

### Changed — `omy.Utils` (expression engine: shared metadata of simplified terms, mission C3a)
- `ExpressionSimplifier`: the canonicalizations of sums and products read back, from a table of the running public operation,
  the raw structural hashes and canonical-order keys an earlier canonicalization of the same operation computed for the same
  node (keys only under the same lexical scope frames), instead of computing them again at every level of a level by level
  chain. Only the levels that collected a canonicalized operand store their values; flattened chains, two-term sums and
  two-factor products only read the table, so simple simplifications allocate exactly what they did. Every public operation,
  nested ones included, starts with an empty table. **Results, exceptions, user calls and transformation visits are
  unchanged** (S5 byte-identical); structural visits decrease by the walks avoided. Internal groundwork for mission C3:
  `SimplifiedExpressionInfo` and `CanonicalizationState` (`Canonical` proven for leaves only). See
  `docs/expressions/SimplifierFlatten.md` §11.
### Added — `omy.Utils` (expression engine: flatten rule dispatcher)
- A `[Flatten]` rule may be declared `Expression? Rule(Expression source, FlattenedTerm[] terms, FlattenRuleDispatcher
  dispatcher)`. The new delegate `FlattenRuleDispatcher(Expression node, out Expression? result)` applies to a prepared node
  of an operator of the chain's group the signature rules (`[ExpressionSignature]`) that the group covers: the plan's
  candidates of that node type, in declaration order, through the same dispatch as the traversal (signature `Match`,
  parameter constraints, `Single`/`Expression[]`/positional shapes and their `null` results, fast invokers, exception
  contract, effect gate, budgets, tracing). It prepares nothing, extracts no chain, calls no flatten rule and does not
  finalize; each call counts one transformation visit. Dispatchers belong to the transformer instance (one per group), never
  to the shared plan. A single operation (`a + b`) is a chain of two terms, as before.
- **Declining with a dispatcher.** When every rule of a group that holds a dispatcher rule returns `null`, the chain is
  finalized node by node **without** the group's signature rules on its own nodes (they ran under the rule's control); its
  operands are transformed as usual. Groups whose rules use the two existing signatures keep the historical fallback, and
  a chain refused by the admission keeps the historical path with its rules. Invalid shapes fail the construction of the
  transformer. See `docs/expressions/FlattenArchitecture.md` §21.
- `ExpressionSimplifier`: its flatten rule receives the dispatcher, through which the fallback of an anchored chain runs the
  additive rules of each level (previously through the prepared-operand entry of the engine). **Results, user calls,
  exceptions and budgets are unchanged** (S5 byte-identical); in a trace, such a level is now a dispatch treatment without
  a `Finalize` event.

### Fixed — `omy.Utils` (expression simplifier: `(-t) / u` on signed integers, C3A-01, compatibility entry C-09)
- **Behavior change.** `ExpressionSimplifier` no longer rewrites `(-t) / u` as `-(t / u)` when the type is `short`, `int` or
  `long`, under every policy and for derived simplifiers. When `t` evaluates to `MinValue`, `-t` wraps to `MinValue`, so the
  source divides `MinValue` while the rewrite negated the quotient of `MinValue`: `int.MinValue` and `2` gave `1073741824`
  instead of `-1073741824`, for every divisor except `0`, `1` and `-1` (compiled `short` keeps the intermediate in 32 bits
  and was not affected; interpreted `short` was). The mirror `t / (-u) -> -(t / u)` was already declined for these types
  since C-06; both directions now agree. `float`, `double` and `decimal`, where the rewrite is exact, are unchanged, as are
  every other rule. Code relying on the old shape `-(t / u)` for a signed integral division now receives `(-t) / u`. See
  `docs/expressions/ArchitectureC-Audit.md` §8.5.

### Changed — `omy.Utils` (expression engine: declarative flatten configuration)
- The flatten engine no longer knows any operator: a declaration states couples (a direct binary operation, which passes
  a two-valued context unchanged to both operands, and an optional inverse one, which inverts it for its right operand) and
  unary operators (which invert it), and each term carries the direct or inverse operation of its couple. The additive
  and multiplicative families, their five fixed slots and their hard-coded inversions are removed; any binary or unary
  node type can be declared, and the developer is responsible for its meaning. **The results of the existing
  declarations are unchanged** (`a - (b - c)` → `+a -b +c`, `-(a - (b - c))` → `-a +b -c`, `a / (b / c)` → `*a /b *c`,
  `(a * b) / (c * d)` → `*a *b /c /d`), as are those of `ExpressionSimplifier`.
- `FlattenAttribute(params ExpressionType[])` (unreleased) is replaced by `Flatten(direct)`, `Flatten(direct, inverse)`,
  `Flatten(direct, inverse, unaryOperator)` and `Flatten(direct[], inverse[])`, whose couples, associated by index, are
  independent chains. New `FlattenUnaryAttribute(operation, UnaryOperatorBinding)`, repeatable: `FirstGroup` binds the
  operator to the first couple (`-x` roots a chain, the historical behavior of the simplified constructor),
  `OperandGroup` to the couple its operand alone identifies (`-(a * b)` → `/a /b`, `a * -x` → `*a *(-x)`), never merging
  two couples. The unary operators belong to the effective `[Flatten]` declaration (never merged across overrides).
  Inconsistent or ambiguous declarations fail the construction of the transformer with a message naming the rule. See
  `docs/expressions/FlattenArchitecture.md` §2.

### Fixed — `omy.Utils` (expression engine: unchanged calls holding an extension node, ETC R4)
- A method call or an invocation whose children are all unchanged and one of whose direct children is an extension node
  (a user subclass of `Expression`) is no longer rebuilt by the transformers (preparation, `CopyExpression`, substitution):
  the rebuild only made `Expression.Call`/`Expression.Invoke` validate that node again, reading its virtual `NodeType` and
  `Type`, so a node forbidding these reads once the tree is built made `ExpressionSimplifier.Simplify` throw. Ordinary
  calls and invocations keep their historical rebuild and identities (a derived simplifier's `base.FinalizeExpression`
  still returns a distinct copy). A call whose receiver or another argument changed is still rebuilt, and the framework
  factory still validates the extension node; the other families (unary, binary, conditional, …) are unchanged.

### Changed — `omy.Utils` (expression simplifier: additive chains holding one effectful call simplified at once)
- Under the default policy, `ExpressionSimplifier` canonicalizes at once an *anchored* chain: a linear chain (distinct
  parameters, distinct coefficients, at most two constants) plus exactly one static call of a runtime method that is not
  inert for the effect analysis (an unknown method, or an allow-list function that may throw), held on the spine of the
  chain. The effect gate refuses every rule at every level of such a chain, so each level is only its canonicalization,
  and they compose into one: **the result, the order of user code and the exceptions are the level by level ones**; every
  operand is prepared once and the call stays pinned in place. `F() + x1 + ... + x127`: 1,280 µs → 25 µs, 2.07 MB →
  48 KB. Inert calls (`Math.Sin`), several calls, explicit policies and derived simplifiers keep the level by level
  treatment. See `docs/expressions/SimplifierFlatten.md` §10.

### Changed — `omy.Utils` (expression simplifier: refused additive chains are no longer walked again)
- The admission of the flatten rule of `ExpressionSimplifier` records, for the running operation, the nodes below a refused
  chain that contain the cause of the refusal (a refusal is inherited by every chain that contains its cause), so the level
  by level fallback, which offers each of them in turn, refuses them by one lookup instead of walking down to the cause
  again: on `sin(x0) + x1 + ... + x63`, 679,056 admission visits become 41,727 and no node is examined twice. **No
  admission decision changes**, so results, user-code calls and exceptions are unchanged; the table is dropped with the
  outermost operation. The operand sets of the walk keep their first entries inline (a chain refused within a few terms
  allocates nothing: −11.9 % allocations on `H 64`). Measured: −7 to −23 % on chains refused deep down; admitted short
  chains up to 0.5–2 µs slower (a fixed cost per term, measured before a fix of its likely cause and not re-measured).
  See `docs/expressions/SimplifierFlatten.md` §9.

### Changed — `omy.Utils` (expression simplifier: linear sums canonicalized at once)
- `ExpressionSimplifier` (the built-in type, under every policy) canonicalizes a *linear* additive chain once, from the
  terms of the whole chain, instead of once per level: a sum or difference of distinct parameters, finite non-zero
  constants (two at most) and products of a parameter by another parameter or by a constant, of type `double`, `float`,
  `int`, `long`, `uint` or `ulong`, without a subtracted group. **The results are unchanged** (same trees, same user-code
  calls, same exceptions); every other chain, and every derived simplifier, keeps the level by level treatment. The work
  is much lower on these chains (`x0 - x1 - ... - x11` with free parameters: 39,011 treatments before, 13 now), so a
  chain the resource budget refused may now be accepted (`x0 - ... - x15` was refused by the default budget), and such a
  chain no longer recurses: 100,000 terms are simplified on a 256 KiB stack when the limits allow that depth. Traces of
  these chains show one treatment per chain; a chain that is not linear reports the new rejection reason
  `ExpressionRuleRejection.ChainNotAdmitted` at the detailed level. See `docs/expressions/SimplifierFlatten.md`.

### Added — `omy.Utils` (expression engine: flatten rules)
- `ExpressionTransformer` rules can receive a whole arithmetic chain at once: a method marked with the new
  `FlattenAttribute` (for example `[Flatten(ExpressionType.Add, ExpressionType.Subtract, ExpressionType.Negate)]` or
  `[Flatten(ExpressionType.Multiply, ExpressionType.Divide)]`) receives the chain as a `FlattenedTerm[]` (operation,
  raw operand, source index), optionally preceded by the source node, before the chain is traversed. The extraction is
  iterative and counted in the resource budgets; a `null` result falls back to the historical node-by-node processing.
  `ExpressionTransformer.RebuildFlattenedChain` rebuilds a chain with new operands and its original grouping. Opt-in:
  a transformer that declares no such rule, including `ExpressionSimplifier`, `ExpressionDerivation<T>` and
  `ExpressionIntegration<T>`, is unchanged. New trace event kind `ExpressionTransformEventKind.ChainFlattened` and
  `ExpressionTransformRuleInfo.FlattenedNodeTypes`. See `docs/expressions/FlattenArchitecture.md`.

### Changed — `omy.Utils` (expression engine: resource limits, ETC R1a-Security)
- **Behavioural change — resource limits on by default.** `ExpressionSimplifier.Simplify`/`Transform`,
  `ExpressionComparer.Equals`/`GetHashCode`, `ExpressionExtensions.Simplify` and every `ExpressionTransformer` subclass
  (through `TransformCore`/`ReplaceArguments`) now refuse an input deeper than 512 levels or larger than 50,000 logical
  nodes, and stop an operation after 1,000,000 transformation visits or 10,000,000 structural visits, with the new
  `ExpressionResourceLimitException` (`Kind`: `Depth`, `Nodes`, `Work`, `StructuralWork`, `Stack`; `Limit`;
  `Observed`). Before, such inputs could run for minutes, allocate tens of gigabytes, or terminate the process with a
  stack overflow. A recursion that would exhaust the thread's stack now ends with `Kind = Stack` instead of a process
  crash. `ExpressionComparer.Equals(x, x)` on the same instance still returns `true` without validating `x`.
- New public API: `ExpressionResourceLimits` (`Default`, `Unlimited`, `MaxDepth`, `MaxNodes`, `MaxTransformVisits`,
  `MaxStructuralVisits`), `ExpressionResourceLimitException`, `ExpressionResourceLimitKind`,
  `new ExpressionSimplifier(ExpressionResourceLimits)`, `ExpressionComparer.Create(ExpressionResourceLimits)` and
  `ExpressionComparer.ResourceLimits`, and the protected `ExpressionTransformer(ExpressionResourceLimits)` constructor and
  `ResourceLimits` property. A call made from a rule or from user code while another expression operation runs on the
  same thread shares that operation's budget and can only tighten it.
- An exception thrown by the resource limits (or by the stack guard) inside a transformation rule is no longer wrapped
  in a `TargetInvocationException`; every other exception of a rule keeps its historical wrapping.

### Fixed — `omy.Utils` (dates: the culture's selected calendar)
- `DateFormula` (`Calculate`, `Compile`, `ToExpression`) and `DateUtils.StartOf` / `EndOf` with a `CultureInfo` (and the
  `DayOfWeek` overloads, on the current culture) now use the culture's selected calendar,
  `CultureInfo.DateTimeFormat.Calendar`, instead of its default calendar `CultureInfo.Calendar`; the first day of the
  week was already read from `DateTimeFormat`, and the `DateTimeFormatInfo` overloads already used its calendar. A
  caller can now choose one of the culture's optional calendars on a clone: with `ar-SA` and `UmAlQuraCalendar`,
  `new DateTime(2023, 3, 15).Calculate("NS+1Y", culture)` is 2023-03-23 on every platform, with `GregorianCalendar`
  2023-04-01. Before, the platform's default calendar of the culture always applied (`ar-SA`: Umm al-Qura on Windows,
  Gregorian with the Linux ICU data). Unchanged for a culture whose calendar was not changed; for the current culture
  on Windows, a calendar chosen in the user's regional settings now applies.
- The compiled-formula cache distinguishes the calendar (its type and, for `HijriCalendar`, its `HijriAdjustment`, for
  `GregorianCalendar`, its `CalendarType`) and the first day of the week, so two cultures with the same name but a
  different selection no longer share a cached delegate. A compiled formula (`Compile`, `ToExpression`, the cache) is a
  read-only snapshot of the culture's `DateTimeFormat`: changing the culture or its calendar afterwards no longer
  reaches it.

### Changed — `omy.Utils.NumberToString` (NTS-54, NTS-35, NTS-34 and NTS-56 closed: no open NumberToString item remains)
- **Behavioural change — decimals (NTS-34).** `DecimalReadingMode.LanguageDefault` (the default of `Convert(decimal)`,
  `Convert(double)` and `Convert(decimal, int, …)`) now throws `NotSupportedException` for a non-empty decimal part in
  the languages where no source establishes the automatic digit-by-digit reading, or where the normative reading
  cannot be rendered (declined fraction nouns, the decimal part read as a number): AR, BG, CA, CS, EE, EL, EU, FA, FI,
  GL, HE, HI, HR, HU, ID, MS, IT, JA, KO, NL, PL, PT, RO, RU, SK, SV, SW, TR, UK, VN, WO, ZU and their regional
  cultures, through `decimalDigitByDigitMaxDigits="0"`. Before: `NL` `Convert(21.05m)` = `eenentwintig komma nul vijf`;
  now: `NotSupportedException`. Callers wanting that reading request it: `Convert(21.05m, -1, new DecimalFormatOptions {
  ReadingMode = DecimalReadingMode.DigitByDigit })` returns the same text as before. Integers, `DecimalSuffix` and
  `OmitZeroDecimals` are unaffected. DE, DA, NO, ES and ZH keep their digit-by-digit reading (sourced), FR and EN their
  named fractions. Matrix and sources: `Utils.NumberToString/docs/NTS-34-decimal-reading-audit.md`.
- Romanian (RO, RO-RO): a scale multiplier agrees with its noun (NTS-54). Before *mii* (feminine) the whole multiplier
  is feminine: `douăsprezece mii` (was `doisprezece mii`; DOOM 2 §6.4), `douăzeci și două de mii`, `o sută două mii`,
  `douăzeci și una de mii` (was `douăzeci și unu de mii`), `o sută una mii` (was `o sută unu mii`): a final *unu*
  agrees with *mii* even after a hundred (Institute of Linguistics of the Romanian Academy, CNA reports 2010: *o sută
  şaizeci şi una de mii de lei*, *o sută una zile*), as the existing ordinals already wrote.
  Before the neuter *milioane* / *miliarde*: `douăzeci și două de milioane`, `douăsprezece miliarde`, `douăzeci și unu
  de milioane` (unchanged). New value `neutru` of the `gen` dimension (one masculine, two feminine). The `de`
  connector is unchanged.
- Polish (PL): cardinals above 999 999 on the long scale (NTS-35; SJP PWN, Wielki słownik ortograficzny PWN): `jeden
  milion`, `dwa miliony`, `pięć milionów`, `dwadzieścia dwa miliardy`, `jeden bilion`, `jeden biliard`, `jeden
  kwadrylion`, `jeden nonilion`, … without upper bound (`MaxNumber` is now `null`; was 999 999). The ordinals keep
  their validated domain (1–999 999): the million and above still throw `NotSupportedException`.
- Danish (DA, DA-DK) and Norwegian Bokmål (NO, NB, NB-NO): the compound tens 21–99 are one word (NTS-56; Dansk
  Sprognævn "Talord under 100 skrives i ét ord", Bokmålsordboka *tjueen*): `enogtyve` (was `en og tyve`),
  `nioghalvfems`, `fire hundrede og niogtyve`, `enogtyve tusind`; `tjueen` (was `tjue en`), `nittini`, `ett hundre
  tjueen`, `tjueen tusen`. The digit-by-digit decimals carry the corrected integer part (`enogtyve komma nul fem`,
  `tjueen komma null fem`). Ordinals were already fused and are unchanged.
- Configuration only: no public type or member added or removed.

### Fixed — `omy.Utils.NumberToString` (NTS-53 closed: Catalan, Galician and Romanian numerals)
- Catalan (CA, ca-ES, ca-ES-valencia) writes the plural of *milió* `milions` (IEC, Ortografia catalana §4.4.2.2a: *dos
  milions cent mil*): `dos milions` (was `dos milións`). 10^9 is `mil milions` (DIEC2 "miliard"; was `un mil milió`),
  the multiplier of *milió* being a complete cardinal through the ES/EU `pairedScalesFrom="2"`: `dos mil cinc-cents
  milions` (was `dos mil milións cinc-cents milións`), `mil un milions`, `mil milions d'euros`. The ordinals of the round
  millions are `milionè`, `dos milionè`, `mil milionè`, feminine `milionena` (the IEC attests `milionè` and
  `milionèsim`, GBU §18.5, and prefers the `-è` series, GIEC §17.2.5; were `un milióè`, `dos miliónsè`, `un mil
  milióè`). Under `gender=femení` the multiplier of the masculine *milió* stays masculine (GEIEC §12.3.2): `dos-cents
  milions`, `dos-cents milionena` (was `dues-centes milions`); the thousands keep agreeing (`dues-centes mil`).
- Galician (GL, gl-ES): 10^9 is `mil millóns` (RAG, "eón"; was `un mil millón`), `dous mil cincocentos millóns`, `mil
  millóns de euros`, through the same pairing; under `gender=feminino` the multiplier of *millón* stays masculine:
  `douscentos millóns` (was `douscentas millóns`).
- Romanian (RO, RO-RO) no longer inserts `de` between a scale multiplier ending on one to nineteen and its noun (GALR
  2005): `o sută nouăsprezece mii` (was `o sută nouăsprezece de mii`), `o sută unu milioane`; `o sută douăzeci de mii`
  is unchanged. One before a currency noun takes its attributive form (DEX, "unu"): `un euro`, `un leu și un ban`, `o
  liră` (were `unu euro`, `una liră`); the cardinal `unu` and the compounds (`douăzeci și unu de euro`, `o sută unu
  euro`) are unchanged.
- Added `<ScaleConnector default><Substitution value numberRange numberModulo scales /></ScaleConnector>` (public
  `ScaleConnectorRules`, `ScaleConnectorRule`, `ScaleConnectorType`, `ScaleConnectorSubstitutionType`,
  `LanguageType.ScaleConnectorRules`, `NumberToStringConverterOptions.ScaleConnectorRules`,
  `NumberToStringConverter.ScaleConnectorRules`; additive): the connector between a scale multiplier and its noun,
  decided on the whole multiplier (a paired one included) and the scale; the most specific substitution wins, the
  first declared at equal specificity. The `scaleConnector`/`scaleConnectorThreshold` attributes and options keep their
  meaning and act as its last declared substitution, so Romanian keeps `ScaleConnector == "de"` and
  `ScaleConnectorThreshold == 20`. No other converter's output changed (dump of the 74 converters).

### Fixed — `omy.Utils.NumberToString` (NTS-52 closed: currency noun connectors)
- French (FR, FR-fr, FR-ca, FR-be, FR-ch) introduces the currency noun with `de` after a numeral ending on *million*,
  *milliard* …, elided before a vowel (Académie française, OQLF): `un-million d'euros` (was `un-million euros`),
  `deux-millions d'euros`, `un-million de francs`, `deux-milliards-cinq-cents-millions d'euros`; `un-million-deux-cent-mille
  euros`, `un-million-un euros` are unchanged.
- Catalan (CA, ca-ES, ca-ES-valencia) likewise, elided before a vowel or a mute *h* but not before a consonantal *i*/*u*
  (UOC): `un milió d'euros`, `un milió de pessetes`, `un milió d'hores`, `un milió de iens`.
- Galician (GL, gl-ES) introduces it with `de` (RAG, "millón"): `un millón de euros`, `dous millóns de euros`.
- Romanian (RO, RO-RO) introduces the noun with `de` from twenty, except after a compound ending on one to nineteen
  (GALR 2005): `douăzeci de euro`, `o sută de euro`, `un milion de euro`, `doi lei și douăzeci de bani`; `o sută unu
  euro`, `o sută nouăsprezece euro`, `două milioane trei sute opt lei` keep the noun directly.
- Portuguese is audited only: *um milhão de* is attested (Priberam), but the cardinal domain stops at 999 999, so no
  output changed. Spanish and Italian keep the NTS-51 shorthand, so their output and their public
  `CurrencyTerminalScaleConnector` (`de`, `di`) are unchanged.
- Added `<Currency><NounConnector default nounSeparator><Substitution value nounSeparator terminalScales numberRange
  numberModulo beforeNoun /></NounConnector>` (public `CurrencyNounConnector`, `CurrencyNounConnectorRule`,
  `CurrencyNounConnectorType`, `CurrencyNounConnectorSubstitutionType`, `CurrencyType.NounConnector`,
  `NumberToStringConverterOptions.CurrencyNounConnector`, `NumberToStringConverter.CurrencyNounConnector`; additive): a
  default connector and contextual substitutions; the matching substitution with the most constraints wins, the first
  declared at equal specificity. The NTS-51 `terminalScaleConnector`/`terminalScales` attributes and options remain as
  a shorthand for one substitution; combining them with a `NounConnector` is rejected.

### Fixed — `omy.Utils.NumberToString` (NTS-50 closed: Basque ordinal of zero)
- Basque forms the ordinal of zero, `zerogarren` (EU and eu-ES, previously `NotSupportedException`), listed by
  Euskaltzaindia rule 203 (2025) §5. It is the general rule (the cardinal `zero` + `-garren`); only the domain guard
  changed, now 0–999 999 999 999. No cardinal, fraction, decimal, clock or currency output changed.

### Fixed — `omy.Utils.NumberToString` (NTS-51 closed: Spanish and Italian currency phrases)
- Spanish introduces the currency noun with `de` after a numeral ending on *millón* (DPD "cardinales" §6): `un millón
  de euros` (was `un millón euros`), `dos millones de euros`, `veintiún millones de euros`, `mil millones de euros`,
  `dos mil quinientos millones de euros`; a numeral ending on another cardinal keeps the noun directly: `un millón
  doscientos mil euros`, `un millón un euros`, `mil euros`. Feminine currencies keep the masculine noun: `un millón de
  pesetas`.
- Italian apocopates the currency numeral *uno* alone before a noun taking the article *il* (Treccani, "uno"): `un
  euro` (was `uno euro`), `un euro e un centesimo`; `uno scellino`, `uno zloty`, `uno yen` keep it, and the compounds
  stay invariable: `ventuno euro`, `un milione e uno euro`. Standalone cardinals, ordinals and clocks are unchanged.
- Italian introduces the currency noun with `di` after a numeral ending on *milione*, *miliardo* … (Treccani,
  "milione", "miliardo"): `un milione di euro` (was `un milione euro`), `due miliardi di euro`, `un miliardo e un
  milione di euro`; `un milione e uno euro`, `due milioni e centomila euro`, `mille euro` are unchanged.
- Added to `<Currency>` (public `CurrencyType`, additive): the `terminalScaleConnector` and `terminalScales`
  attributes (`NumberToStringConverterOptions` and `NumberToStringConverter.CurrencyTerminalScaleConnector`,
  `CurrencyTerminalScales`): a connector between the numeral and the noun when the numeral ends, structurally, on a
  listed scale noun; and `<Replacement>` children (public `CurrencyReplacementType`, `CurrencyReplacementRule`,
  `CurrencyReplacements`): replacements of the currency numeral only, optionally blocked before nouns beginning with
  one of `exceptBeforeNoun`. Absent: historical behaviour. A `<Currency>` redeclared through `baseOn` still replaces
  the parent's as a whole.

### Fixed — `omy.Utils.NumberToString` (NTS-30 closed: Vietnamese zero classes, Spanish currency apocope)
- Vietnamese reads a whole zero class between two non-zero classes: `năm mươi triệu không nghìn một trăm linh hai`
  (50 000 102, was `năm mươi triệu một trăm linh hai`), `một triệu không nghìn không trăm linh năm` (SGK Toán 4).
  Trailing zero classes stay silent (`năm mươi triệu`); every composite reusing the cardinal follows (negatives,
  decimals, fractions, currencies). The ordinals of these values are now formed (`thứ một triệu không nghìn không
  trăm linh năm`); two consecutive zero classes, read class by class but not attested, keep a closed ordinal.
- Spanish currency numerals take the attributive apocope of DPD "uno" §2.2: `un euro` (was `uno euro`), `veintiún
  euros`, `treinta y un euros con veintiún céntimos`, for any caller-defined masculine currency; a feminine currency
  declared through `CurrencyDefinition.UnitForcedVariants` reads `una peseta`, `veintiuna pesetas`. Standalone
  cardinals, time units and clocks are unchanged.
- Added the optional `internalZeroGroupString` attribute of `<Language>` (`NumberToStringConverterOptions` and
  `NumberToStringConverter.InternalZeroGroupString`, `LanguageType.InternalZeroGroupString`, additive): the multiplier
  text of a whole zero group between two non-zero groups. Absent: historical behaviour.
- Added the optional `<Currency forceVariants>` element of `<Language>` (public `CurrencyType`,
  `LanguageType.Currency`, `NumberToStringConverterOptions.CurrencyForcedVariants`,
  `NumberToStringConverter.CurrencyForcedVariants`, additive): variants forced on every currency numeral. Precedence:
  caller variants < language currency context < `CurrencyDefinition` forced variants. Absent: historical behaviour.

### Fixed — `omy.Utils.NumberToString` (NTS-38 closed: Spanish and Basque ordinals from the million)
- Basque ordinals follow Euskaltzaindia rule 203 (2025) §5: `milioigarren` (1 000 000, was `milioi batgarren`),
  `bi milioigarren`, `milioi bat eta batgarren`, and are opened to the whole cardinal domain: `mila milioigarren`
  (10^9), `mila milioi eta batgarren`, `bi mila milioigarren` (previously `NotSupportedException`).
- Spanish ordinals are opened from 10^9 after DPD "ordinales" §2d and DLE *milmillonésimo*: `milmillonésimo`,
  `milmillonésimo primero`, feminine `milmillonésima primera`. A multiplier of *millón* written in several words
  (`dos mil millones`, `mil un millones`) still fails closed, like `ciento cincuenta millones`.
- `<OrdinalScale>` reads a round value of the unnamed upper half of a pair (`pairedScalesFrom`) at the named scale
  below it, its multiplier spanning the pair, as the cardinal does. No built-in output changed outside ES and EU.

### Fixed — `omy.Utils.NumberToString` (NTS-33: French ordinals derived from base forms)
- French ordinals are derived from the base of their last constituent instead of the agreed cardinal: `deux centième`
  (was `deux centsième`), `deux millionième` (was `deux millionsième`), `trois cent millionième` (was `trois cents
  millionsième`), `dix milliardième`, `deux billionième`, and `millionième`, `milliardième` for the round scale values
  of one (was `un millionième`, the fraction reading). Belgian French also derives `cent quatre-vingtième` and
  `quatre-vingt millionième` (was `cent quatre-vingtsième`). The feminine keeps a masculine multiplier before the
  masculine scale nouns (`vingt et un millionième`). Cardinals, fractions (`deux centièmes`, `deux millionièmes`),
  decimals, currencies, dates and times are byte-identical; non-round ordinals keep their leading groups cardinal
  (`deux millions unième`). Sources: OQLF (*Écriture des fractions*; *Pluriel de vingt, de cent et de mille*), CCDMD,
  Larousse.
- Added the optional `ordinalBaseString` attribute of `<Digit>` (public `DigitType.OrdinalBaseString`, additive): the
  derivational base used instead of `string` when the digit ends the constituent an ordinal is derived from (the
  lowest group of a cardinal-based ordinal, or the multiplier of an `<OrdinalScale>` value). Absent: historical
  behaviour; an empty or blank value is rejected.

### Fixed — `omy.Utils.NumberToString` (NTS-48: French *vingt*/*cent* agreement)
- French cardinals agree *vingt* and *cent* after the OQLF rule: `quatre-vingts` (80, was `quatre-vingt`),
  `cent quatre-vingts`, `quatre-vingts millions`, and invariable before *mille*: `deux cent mille` (was `deux cents
  mille`), FR-be `quatre-vingt mille` (was `quatre-vingts mille`); `deux cents millions` is unchanged. Fraction
  numerators, decimals, currencies, years and the ordinals built on these cardinals follow (`quatre-vingts
  dix-millièmes`, `deux cent millième`). Configuration only, through the existing `<Groups onScale="1">` tables,
  redeclared by FR-be and FR-ch with their own tens; no engine or API change.

### Changed — `omy.Utils.NumberToString` (NTS-49: French numerals in the 1990 rectified spelling)
- **Output change for every French compound numeral (FR, FR-be, FR-ch).** Every element of a numeral is joined by a
  hyphen, after rule 1 of the 1990 spelling rectifications ("Les numéraux composés sont systématiquement reliés par des
  traits d'union"): `vingt-et-un`, `dix-sept`, `deux-cent-mille`, `deux-millions-trois-cent-mille`, `deux-millionième`,
  `mille-neuf-cent-quatre-vingts`. The words around the numeral keep their spaces (`vingt-cinq millièmes`,
  `vingt-et-un virgule cinq dixièmes`, `moins vingt-deux`, `vingt-et-un euros`). FR 81 is `quatre-vingt-un` (was
  `quatre vingt et un`) and 71 `soixante-et-onze` (was `soixante onze`). Configuration only; no API change.

### Changed — `omy.Utils.NumberToString` (NTS-26 closed by documentation)
- No output change. The Wolof nested multipliers keep the inner genitive `-i` (`ñaari téeméeri milyoŋ`) as a retained
  library convention: the form without it is attested as well (Wolof Ajami Reader, Gaye 1980, Kosogorova 2023), so
  the evidence shows variation, not a defect. See `Utils.NumberToString/docs/NTS-26-wolof-nested-linker-choice.md`.

### Added — `omy.Utils.NumberToString`
- Added the `<OrdinalScale scales multiplierSeparator>` ordinal primitive (XSD `OrdinalScaleType`,
  additive `OrdinalScaleRule` record, `NumberToStringConverterOptions.OrdinalScaleRules`, converter
  `OrdinalScaleRules`): the ordinal of a round scale value is formed on the singular scale noun (the
  multiplier one dropped, a larger multiplier as its own cardinal), then through the usual ordinal
  replacements, stems and variant suffix — never on the assembled cardinal.
- Added the `<OrdinalComposition for divisor separator>` ordinal primitive (XSD
  `OrdinalCompositionType`, additive `OrdinalCompositionRule` record,
  `NumberToStringConverterOptions.OrdinalCompositionRules`, converter `OrdinalCompositionRules`): the
  ordinal of a covered value is ordinal(head) + separator + ordinal(tail), split numerically; each
  part goes through the whole ordinal pipeline with the caller's variants, and adjustment, end
  triggers and finalization run once. Overlapping rules are rejected; `baseOn` replaces the list.
- Added scale lexical forms: `<NumberScale><ScaleForm scale formSelector>` (XSD, `ScaleFormEntry`),
  `NumberToStringConverterOptions.ScaleForms` / `ScaleFormSelectors` and the converter's read-only
  `ScaleForms` / `ScaleFormSelectors`. The existing `ILexicalFormSelector` chooses the form of a
  scale noun from its group multiplier; scales without configuration keep the historical
  singular/plural name. Added `ArabicScaleLexicalFormSelector`.
- Added ordinal-only replacements: `<Replacement>` inside `<Ordinals>` and inside an ordinal
  `<Variant>`, `NumberToStringConverterOptions.OrdinalReplacements`, converter
  `OrdinalReplacements`, and `OrdinalVariantRule.Replacements` through an additional constructor
  overload (the existing constructor is unchanged). They apply to the assembled cardinal before the
  ordinal word/stem/suffix transformation and never affect cardinal conversions.
- Added `ZeroOrdinalUnsupportedLanguageSpecifics`, a shared opt-in guard rejecting the ordinal of
  zero.
- Added the `<OrdinalStem from to>` ordinal primitive (XSD `OrdinalStemType`, additive
  `OrdinalStemRule` record, `NumberToStringConverterOptions.OrdinalStemRules` and converter
  `OrdinalStemRules`): on the suffixed ordinal path the longest matching ending of the last word is
  rewritten before the effective (base or variant) suffix is appended. Exceptions and exact word
  rules keep priority, `removeTrailing` applies unchanged when no stem rule matches, rules are
  validated, snapshotted and sorted once at construction, and `baseOn` merges them by `from`.
- Added the `<Fusion>` morphological composition primitive: `<Digit>` elements (Groups levels 2+)
  and the additive `DigitType.Fusions` / `FusionType` model accept rules (`for`, `removeLeft`,
  `removeRight`, `left`, `right`) that join a digit and its lower sub-group directly, with edge
  changes, instead of through `buildString` (e.g. Italian `venti + uno → ventuno`). Rules are
  cumulative by range specificity, validated strictly at load (conflicts, domain, empty values,
  absent edges, intra-group connector overlap) and compiled into immutable lookup tables.
- Added `ItalianOrdinalLanguageSpecifics`, restricting Italian ordinals to verified forms.
- Added `WolofOrdinalLanguageSpecifics`, a domain guard rejecting the Wolof ordinals of zero and of the round thousands.

### Fixed — `omy.Utils.NumberToString` (NTS-47: last audit of NTS-42)
- Slovak fractions whose numerator ends in a generated `-ón` scale noun after one, which failed closed in the genitive,
  now read its genitive singular in `-óna` (`jedného bilióna tretín`, `jedného trilióna tretín`, `jedného kvadrilióna
  tretín`, up to the engine's own names such as `jedného milikvadrilióna tretín`), after the Pravidlá slovenského
  pravopisu (`bilión`, `trilión`, `kvadrilión`, `kvintilión -a`) and the `dub` declension of the series (Kultúra slova
  2003). Configuration only: one `singular.genitive` key on the SK `<GeneratedScaleForm>`; no public API or XSD change.
- NTS-42 is closed. The Czech and Slovak `lomeno`/`lomené` readings under an external case (grammatical construction
  not established) and the Czech zero numerator in an oblique case (`nula` attested both declined and indeclinable, no
  canonical form) are deliberately unsupported: `ConvertFraction` throws `NotSupportedException` for them by decision,
  documented in `Utils.NumberToString/docs/NTS-42-deliberate-closures.md` and next to the CS and SK language specifics.

### Fixed — `omy.Utils.NumberToString` (NTS-46: NTS-42 E/UK and F/UK closed)
- Ukrainian fractions with a zero numerator, which failed closed in every case, now read `нуль` declined as a noun with
  the denominator in the genitive plural, as after `тисяча` (`нуль третіх`, `нуля третіх`, `нулеві третіх`, `нулем
  третіх`, `нулю третіх`), after a Ukrainian university course (ПНТУ 2015: the part counted by `нуль` is not declined)
  and the VESUM paradigm of `нуль` (first forms).
- Ukrainian fractions whose numerator reaches 10^12, which failed closed in the oblique cases, now decline the generated
  scale nouns (`одним трильйоном третіх`, `двадцяти одному трильйонові третіх`, `двома квадрильйонами трьома
  трильйонами п'ятьма третіми`). The case forms are `singular.<case>` / `plural.<case>` keys of the UK
  `<GeneratedScaleForm>`, read through the internal `IScaleNounSource` (NTS-42 F), so the plugin holds no generated
  name. Cardinals, nominative fractions and every other language are unchanged; no public API or XSD change.

### Fixed — `omy.Utils.NumberToString` (NTS-45: NTS-42 A, B and E/SK closed)
- Czech fractions whose numerator or scale multiplier ends in a compound *jedna* (21, 101, 1001, 21 000, 21 × 10^12),
  which failed closed in the oblique cases and in the *lomeno* reading, now read: the final one is declined with every
  other part and agrees with what it counts, the noun then in the singular of the case (`dvaceti jedné setiny`, `sto
  jednou třetinou`, `dvaceti jednomu tisíci třetin`, `dvaceti jedné miliardě třetin`, `jedna lomeno dvaceti jedním
  tisícem`). The nominative and accusative are unchanged (`dvacet jedna třetin`).
- Slovak zero numerators with a fraction noun, which failed closed in the oblique cases, now keep `nula` and decline the
  noun (`nula tretinám`, `nula tretinami`), after Peciar (Slovenská reč 1958). The Czech zero and the CS/SK slash
  readings under an oblique case stay closed. No public API, XSD or configuration change; no other language changes.

### Fixed — `omy.Utils.NumberToString` (NTS-36 and NTS-42 F closed)
- Czech and Slovak large-scale names now come from Conway tables in their own spelling (intentional output change from
  10^24): CS `quadrilion` → `kvadrilion`, `quintiliarda` → `kvintiliarda`, `octilion` → `oktilion`,
  `quattuordecilion` → `kvatuordecilion`, `quinquagintilion` → `kvinkvagintilion`, `octingentilion` →
  `oktingentilion`; SK likewise with `-ilión` (`kvadrilión`, `kvadriliarda`, `oktilión`). Every other language is
  unchanged.
- Czech and Slovak fractions from 10^12, which failed closed, now decline the generated scale nouns in every case and in
  the slash reading: CS `jednomu bilionu třetin`, `pěti biliardách třetin`, `jedna lomeno dvěma biliony`; SK `jednému
  biliónu tretín`, `dvoma biliónmi tretín`, `jedna lomené jednou biliardou`. The case forms are `singular.<case>` /
  `plural.<case>` keys of the language's `<GeneratedScaleForm>`, read by the built-in plugins through an internal
  interface of the converter, so the plugins hold no Conway name. The Slovak genitive singular of a generated `-ón`
  noun stays closed (lexical ending). No public API or XSD change.

### Fixed — `omy.Utils.NumberToString` (NTS-25B; NTS-25 closed)
- Indonesian, Malay, Swahili and Turkish large-scale names now come from Conway tables adapted to their own
  spelling, with the mechanisms of their attested loans (intentional output change above the forms already in
  use): no `q`, `x` or Latin `c` remains. ID `deciliun` → `desiliun`, `quattuordeciliun` → `kuatuordesiliun`;
  MS `decilion` → `desilion`; SW `quadrilioni` → `kwadrilioni`, `quintilioni` → `kwintilioni`, `sextilioni` →
  `sekstilioni`, `decilioni` → `desilioni`; TR `seksilyon` → `sekstilyon` (corrected), `decilyon` → `desilyon`,
  `duodecilyon` → `dodesilyon`, `quattuordecilyon` → `katordesilyon`, `centilyon` → `sentilyon`. Turkish keeps
  the morphemes of its attested series (`do`, `kator`, `katragint`, `kenkagint`); Malay inherits the Indonesian
  tables. The two-letter Conway link is `ks` (`sekssentiliun`).
- ID and MS keep the junction between Conway groups: `li` + `un` (10^3003 `miliniliun`, was `miniliun`) and
  `li` + `on` (`milinilion`, was `minilion`). Turkish n = 1000 stays `milnilyon` (a `VoidGroup="ini"` variant
  was evaluated and not adopted). No engine, public API or XSD change.

### Fixed — `omy.Utils.NumberToString` (NTS-25A; NTS-25B open)
- Russian, Bulgarian and Ukrainian large scales now use the short scale with a static milliard
  (intentional output change, the previous long scale was wrong for these languages): 10^12 is
  `триллион`/`трилион`/`трильйон` (was `биллион`/`билион`/`більйон`), 10^15 `квадриллион`, 10^18
  `квинтиллион`. Their names above 10^30 come from the new `SCALE-SHORT-CYRILLIC` base, a Cyrillic
  transliteration of the Conway-Guy-Wechsler tables, instead of mixing scripts (`deciллион` →
  `дециллион`, 10^3003 `миллиниллион`, `милинилион`, `мільнільйон`); Bulgarian (`кватуор`) and
  Ukrainian (і/и spelling) override the tables where their orthography differs.
- Swahili and Turkish keep the Conway junction between groups above the 999th -illion: SW splits its
  suffix into `groupSeparator="li"` + `oni` (10^3003 `milinilioni`, was `minilioni`), TR into `l` + `yon`
  (`milnilyon`, was `minilyon`); the names up to the 999th -illion are unchanged. Turkish accusative
  and dative now inflect every generated scale name (`seksilyonu`, `milnilyona`), not only
  `trilyon`/`katrilyon`/`kentilyon`. ID and MS are unchanged (audited in NTS-25B).
- Prefix table entries accept multi-letter linking consonants: a comma-separated `(start)`/`(end)`
  marker list holds one marker per token (`се(кс,с)` + `(н,кс,с)центи` → `сексцентиллион`); without a
  comma each letter remains a marker. Empty tokens are rejected when the scale is built. No public API
  or XSD schema change.

### Fixed — `omy.Utils.NumberToString` (NTS-24 closed)
- Corrected Conway-Wechsler dynamic scale generation (intentional output change): `undecillion`,
  `vigintillion`, `trigintillion` (and every round tens: `quadragintillion` … `nonagintillion`) and the
  grouped names above the 999th -illion now follow the strict Conway-Guy-Wechsler construction: each
  three-digit group restarts from `Scale0Prefixes` (10^3003 `millinillion`, was `unillinillion`;
  10^3000012 `millinillitrillion`), and a single Conway linking consonant is inserted (`trescentillion`,
  `seducentillion`, `sexoctogintacentillion`). `quinquadecillion`, `sedecillion` and `novendecillion` are
  kept as the systematic Conway forms. Languages inheriting `SCALE-SHORT`/`SCALE-LONG` (EN, EE, ID, MS,
  SW, TR; BG, CS, DA, DE, FR, HR, HU, IT, NO/NB, RU, SK, SV, UK and their regional variants) receive the
  corrected names automatically; German also gains `eine` before the corrected `-illion` names.
- Prefix table entries accept a bracketed ending, `(start)stem[default|-illi=>form](end)`, used when the
  component ends its group (`(ns)trigint[a|-illi=>i]`); an unsupported context is rejected when the
  scale is built, as is an entry with text outside the grammar. `FirstLetterUppercase` now capitalizes
  a grouped name once. An empty entry 1–9 in `Scale0Prefixes`, `UnitsPrefixes`, `TensPrefixes` or
  `HundredsPrefixes` makes the scale bounded (`IsUnbounded` false) and the groups needing it
  unnameable instead of producing a degenerate name; ID declares `mi`/`bi` in `Scale0Prefixes`. No public API or XSD schema change.

### Changed — `omy.Utils.NumberToString` (NTS-23 closed)
- Ewe large-number naming now follows the Conway-Wechsler short scale, anchored by sourced `miliɔn`,
  `biliɔn` and `triliɔn` forms and productively extended to higher `-liɔn` names (`quadriliɔn`,
  `quintiliɔn` …). `EE` inherits the `SCALE-SHORT` prefix tables (`baseOn`), spelled prefix + `li` + `ɔn`;
  its `maxNumber` is removed (unbounded `BigInteger` cardinals, ordinals within `long`). Values up to
  999 999 999 are unchanged. Configuration only: no engine, API or XSD change.

### Added — `omy.Utils.NumberToString` (NTS-20)
- Added `<Groups onScale="…">` (`NumberToStringConverterOptions.ScaleScopedGroups`, converter
  `ScaleScopedGroups`, `ScaleScopedGroups` record, `GroupsListType.OnScale`): digit tables rendering the
  multiplier of the covered scales, validated and compiled at load; `baseOn` merges them by range.
- Added `multiplierPosition="beforeScale|afterScale"` (`ScaleMultiplierPosition` enum, options and
  converter property): the scale noun may precede its multiplier.

### Fixed — `omy.Utils.NumberToString` (NTS-20 and NTS-22 closed)
- Ewe cardinals rebuilt on a sourced orthography (`ɖeka`, `etɔ̃`, `atɔ̃`, `adre`, `asieke`, `wuiɖekɛ`,
  `blaeve vɔ ɖekɛ`, `alafa ɖeka`, `akpe ɖeka`, zero `naneke o`) and Ewe ordinals restored (`-lia` on the
  last element, `gbãtɔ` for 1, zero rejected).
- Ewe large-number domain extended: cardinals and ordinals now reach 999 999 999 with the static
  scale name `miliɔn` (`miliɔn ɖeka akpe alafa ɖeka` = 1 100 000); `biliɔn` and higher are not supported.

### Fixed — `omy.Utils.NumberToString` (NTS-19 closed)
- Wolof cardinals follow decree 2005-992 and the grammars: words separated by spaces instead of
  hyphens (`juróom benn`, `ñaar fukk`), the connective `-i` on the multiplier of hundreds and thousands
  (`ñaari téeméer`, `juróom benni téeméer`, `ñaari junni`, `fukki junni`, `téeméeri junni`), `junni`
  alone for 1000 (was `benn junni`), `ak` before the part below the thousands (`junni ak benn`, was
  `benn junni benn`) and zero `tus` (was `sero`). The domain stays 0–999 999.
- Wolof ordinals use the decree's spelling `-éel` (`ñaaréel`, `fukk ak ñaaréel`; was `-eel`) and are
  supported from 1000 (`junni ak bennéel`); only zero and the round thousands (last element `junni`,
  conflicting forms) throw `NotSupportedException`. Ordinals above 999 999 now throw the engine's
  out-of-range `InvalidOperationException`, as in the other languages, instead of
  `NotSupportedException`.

### Fixed — `omy.Utils.NumberToString` (NTS-16 closed)
- Wolof ordinals take the sourced suffix on the last element of the cardinal (`ñaareel`,
  `fukk ak ñaareel`, `ñaar-fukk ak ñenteel`) instead of the unattested `-ël`; `bu njëkk` stays the
  first. Ordinals from 1000 now throw `NotSupportedException`: the thousands cardinal they would be
  built on is not settled (NTS-19). Superseded by NTS-19 above: spelling `-éel`, ordinals from 1000.
- **Behaviour change:** Ewe no longer supports ordinals (`SupportsOrdinals` is `false`,
  `ConvertOrdinal` throws `NotSupportedException`) instead of producing the unattested `etsõ` +
  cardinal (`etsõ gbãtõ`, `etsõ eve`). The sourced `-lia` formation needs the Ewe cardinals to be
  rebuilt first (NTS-20). Cardinal conversions are unchanged for both languages.

### Fixed — `omy.Utils.NumberToString` (NTS-15, NTS-18 closed)
- Italian ordinals of the round multiples of biliardo and trilione are supported (`biliardesimo`,
  `duebiliardesimo`, `trilionesimo`, `duetrilionesimo`, up to `novetrilionesimo` = 9 × 10^18,
  feminine `biliardesima`) instead of failing closed. Configuration only (`<OrdinalScale
  scales="2..6">`); the domain guard now detects the highest scale from a static table without
  overflow up to `long.MaxValue`.
- Italian 1110–1910, the other non-round thousands above 1999 and the non-round values from a
  million still throw `NotSupportedException`, now as a documented deliberate linguistic limitation
  (no canonical form established by the consulted sources) rather than an open item.

### Fixed — `omy.Utils.NumberToString` (NTS-15, NTS-17)
- Italian ordinals of the round multiples of milione, miliardo and bilione are supported
  (`milionesimo`, `duemilionesimo`, `diecimilionesimo`, `miliardesimo`, `bilionesimo`, feminine
  `milionesima`) instead of failing closed; the non-round values from a million and every value from
  a biliardo still fail closed (NTS-18).
- Italian 1010 is `millesimo decimo` and 100001–100009 are `centomillesimoprimo` …
  `centomillesimonono` (Treccani analytic forms) instead of failing closed; 1110–1910 and the other
  non-round thousands above 1999 still fail closed (NTS-15).

### Fixed — `omy.Utils.NumberToString` (NTS-14)
- Italian millions and above are lower-case separate nouns joined by `e` (`un milione`,
  `due milioni e centomila`, `un milione e uno`, `un miliardo`) instead of `uno Millione`; the
  thousands below a million stay soldered. Italian ordinals of a million and above still fail
  closed (NTS-17).
- Arabic thousands take the form their multiplier governs (`ألف`, `ألفان`, `ثلاثة آلاف`,
  `أحد عشر ألفًا`, `مائة ألف`, `مائتا ألف`, `مائة وألف`); a feminine number no longer changes the
  thousands multiplier.
- Hebrew default/standalone ordinals ending in a teen use the masculine teen (`מאה ואחד עשר`).
- The ordinal of zero is `нулевой` (declined) in Russian and `nullte` (declined) in German; Catalan,
  Valencian, Wolof and Ewe now reject it (`NotSupportedException`) instead of producing unsourced
  forms (`zeroè`, `seroël`, `etsõ zero`).

### Fixed — `omy.Utils.NumberToString` (NTS-13)
- Italian compound ordinals are formed from the soldered cardinal (`ventunesimo`, `ventitreesimo`,
  `ventiseiesimo`, `centunesimo`, `centodecimo`, `milleunesimo`, `duemillesimo`, feminine
  `ventunesima`) for 1–1999 except 1010–1910 and the round thousands up to 999000.
  `ItalianOrdinalLanguageSpecifics` is now only a domain guard: zero, 1010–1910, non-round thousands
  above 1999 (NTS-15) and one million and above (NTS-14) still throw
  `NotSupportedException`.

### Fixed — `omy.Utils.NumberToString` (NTS-10, NTS-11, NTS-12)
- Italian compound cardinals are written as one word (`ventuno`, `ventitré`, `centottanta`,
  `duemila`, `milletré`); the Italian clock uses a five-minute step; `diciannovesimo` is fixed and
  unverified compound ordinals now fail closed instead of producing `ventunoesimo`.
- Hindi cardinals 21–99 are lexicalized (`इक्कीस` instead of `बीस एक`).
- Arabic thousands take the attached `و` connector (`ألف وواحد`), and the feminine variant reaches a
  final unit after `و` (`مائة وواحدة`).
- Hebrew cardinals from 1000 are correct (`אלף`, `אלפיים`, `שלושת אלפים`, `אחד עשר אלף`, `ו` before
  the last element only).
- `ConvertOrdinal(0)` no longer returns the cardinal zero unchanged: without an explicit formation it
  throws `NotSupportedException` (PL, ES, GL, PT, EL, HE); Finnish gains `nollas`.
- Added the additive `ClockTimeRule.DisplayHourRange` property and matching
  `displayHourRange` XML/XSD attribute. Clock rules can now vary by the projected hour after each
  candidate rule's offset and the configured hour cycle; construction validates complete,
  non-overlapping coverage and precompiles a 24-by-60 O(1) lookup.
- Added the optional `ClockTimeRule.SpecialHourPattern` property and matching
  `specialHourPattern` XML/XSD attribute. When set, a configured special-hour word (e.g. "midnight",
  "noon") is rendered through this pattern instead of `Pattern`, so special-hour phrasing can differ
  from the numeric-hour phrasing (e.g. dropping an idiomatic "o'clock"); the pattern is validated and
  precompiled the same way as `Pattern`.
- Added independent `ClockTimeRule.HourForcedVariants` and `AmountForcedVariants` init-only
  properties plus the XML attributes `hourForceVariants` and `amountForceVariants`. Clock rules
  now canonicalize aliases at construction, reject dead forcings, preserve caller dimensions,
  correctly treat forced ordinal variants as intentional, and apply the documented precedence
  defaults < caller < time unit < clock rule without changing the positional record constructor.
  A non-empty clock-hour forcing also supersedes a time unit's legacy literal count-one form.
- Added configurable idiomatic clock-face conversion through `ConvertClockTime(TimeOnly)` and
  `ConvertClockTime(DateTime)`, backed by validated `IntRange<int>` minute positions, nearest
  step rounding, configurable hour forms/offsets and reference-based amounts, reusable
  `SpecialHourRule` handling, 12/24-hour numeric projection, variants, XML/XSD support, and
  built-in French and German rules. Clock patterns are strictly validated and precompiled through
  `StringFormatBuilder`, so inserted values are never rescanned as template text; exact-only versus
  whole-hour special-hour semantics and hour-form capabilities are validated consistently.

### Fixed — `omy.Utils.NumberToString`
- Concrete ordinal conversion now throws `NotSupportedException` when `SupportsOrdinals` is
  false, matching the documented interface contract. An `IOrdinalLanguageSpecifics` plugin now
  contributes to `SupportsOrdinals`, including for ordinal clock-hour validation. Plugin-only
  converters also fail closed when the plugin declines a value; plugin-to-XML fallback remains
  available only when a declarative ordinal pipeline is actually configured.
- **`SpecialHourRule`**: generic, per-hour word replacement for time-of-day rendering (e.g.
  "midnight" for hour 0, "noon" for hour 12), configurable via `<SpecialHour hour="..." value="..."
  wholeHour="...">` inside `<TimeUnits>` or programmatically via
  `NumberToStringConverterOptions.SpecialHours`. Not hardcoded to noon/midnight — any hour and any
  language-specific word can be declared. `wholeHour="false"` (default) replaces the hour only
  when minute and second are both zero (sub-second precision is ignored, matching the rest of
  time-of-day rendering); `wholeHour="true"` replaces it for the whole hour, with non-zero
  minutes/seconds still appended. Applies only to `Convert(TimeOnly)` and the time portion of
  `Convert(DateTime)` — never to `Convert(TimeSpan)`, since a duration has no time-of-day meaning.
  New overloads `Convert(TimeOnly, bool replaceSpecialHours, params string[])` and
  `Convert(DateTime, bool replaceSpecialHours, params string[])` opt out per call; the existing
  `params`-only overloads default to `true`. The interface's default implementations of the new
  overloads forward to the existing `params`-only overload (ignoring the flag), so a third-party
  `INumberToStringConverter` written before this feature keeps working unchanged. Wired into the
  built-in EN (`midnight`/`noon`, minute/second-zero instant only) and FR (`minuit`/`midi`, whole
  hour — "midi quinze") configurations.
  **Known minor source-compat gap:** a call site written as `Convert(time, default)` — an untyped
  `default` literal in place of `variants` — becomes an ambiguous overload call (`CS0121`) now
  that the `bool replaceSpecialHours` overload exists, since the untyped `default` literal
  converts equally well to `bool` and `string[]`. Binary compatibility is unaffected; source call
  sites using this pattern should switch to `[]` or omit `variants` — **not** `default(string[])`,
  which compiles but passes a `null` array that crashes with `NullReferenceException` in variant
  handling.

## [2.0.0-rc.2] - Release candidate

Compatibility baseline for this candidate moves forward to the published `2.0.0-rc.1` (not the
legacy 1.x/0.x packages `2.0.0-rc.1` itself was compared against) - see
[`eng/api-breaking-changes/2.0.0-rc.2.json`](eng/api-breaking-changes/2.0.0-rc.2.json) for the
exact accepted RC1&rarr;RC2 diagnostics. No public API changed relative to `2.0.0-rc.1` for any
manifested package as of this candidate.

## [2.0.0-rc.1] - Release candidate

### `omy.Utils.Fonts`

- **Breaking:** hardened SFNT/TrueType parsing against hostile input (second quality/security audit
  pass, items 21-39 of `Utils.Fonts/TODO-2026-07-19-pass2.md`). Unsigned wire types throughout
  (`numTables`, table offsets/lengths/checksums, `loca` Offset16/32, `cmap` counts/offsets, composite
  glyph indices); new `TrueTypeFontParsingOptions`/`FontValidationMode` (strict/permissive) with
  structured `FontDiagnostic`s and `FontParseException`; bounded resource limits (font/table size,
  table count, `cmap` subtable count, composite glyph depth/components/points) enforced before
  allocation; SFNT directory entries preserved in an ordered list instead of a lossy `SortedSet`
  (duplicate tags, aliases, and overlaps are now detected and policy-driven instead of silently
  dropped); read-only table/font checksum computation instead of temporarily zeroing bytes in the
  source stream; bounded per-table stream slices instead of eagerly duplicating every table into a
  fresh buffer; cycle- and budget-guarded compound glyph resolution; immutable `CmapTable.CMaps` and
  `GlyphCompound.Instructions`.
- **Breaking:** `GlyphCompound.getGlyphIndex(int)` renamed to `GetGlyphIndex(int)` and returns
  `ushort`; `GlyphCompound.Instructions` is `ReadOnlyMemory<byte>` instead of `byte[]`;
  `CmapTable.CMaps` is `IReadOnlyList<CMapFormatBase>` instead of an array; several `short`-typed
  fields widened to `ushort`/`int` (`TrueTypeFont.TablesCount`/`SearchRange`/`EntrySelector`/
  `RangeShift`, `CmapTable.Version`/`NumberSubtables`, `GlyphBase.Length`).
- New: `TrueTypeFont.ParseFont`/`ParseFontAsync` overloads taking `TrueTypeFontParsingOptions`;
  `TrueTypeFont.Diagnostics`; `WriteFont(Stream, TrueTypeFontWritingOptions)`/`WriteFontAsync`.
- Preview language features disabled and `LangVersion` pinned for the package (was not actually
  relying on any preview-only feature).
- See `docs/releasing/MigrationTo2.0.md` and `docs/releasing/AcceptedApiBreaks.md#omy-utils-fonts`.

### `omy.Utils`

- **Breaking:** removed the legacy expression parser/builders, number-to-string model, `SkipList<T>`, symbol tree, `StringFormat`, `RandomEx`, and the removed members enumerated in the [1.2.1 API audit](docs/api/omy.Utils-1.2.1-to-2.0.0-rc.1.md). Some sequential `params` array overloads now accept `IEnumerable<T>`, generic dictionary keys gained `notnull` constraints, `Authenticator` is sealed, and interfaces such as `IAngleCalculator<T>` gained members.
- Nullability annotations are enabled; consumers can receive new source warnings and must recompile.
- `DateFormulaConfiguration.json` is now an embedded resource, so consumers must stop deploying an application-directory copy.
- The package remains `net8.0`, depends on `System.Text.Encoding.CodePages` 9.0.6, and no longer carries the inverted parser project dependency.
- Follow the [migration guide](docs/migration/omy.Utils-1.2.1-to-2.0.0-rc.1.md); these changes justify the major version from published 1.2.1.

### `omy.Utils.Parser` and associated packages

- Established the first API baselines for Source, Diagnostics, Antlr4.Common, Parser, Expressions, and Generators.
- Synchronized all parser packages and `omy.Utils` at exactly `2.0.0-rc.1`, including exact internal NuGet dependencies.
- Added manifest, evaluated-project, `.nuspec`, assembly, packaged-consumer assets, artifact-manifest, reproducibility, and all-or-none NuGet publication gates.

### Core
- `omy.Utils` moves from 1.2.1 to the coordinated major candidate; see the API audit and migration guide.

### IO and serialization
- `omy.Utils.IO` and `omy.Utils.IO.Serialization.Generators` move from 1.2.1 and are validated as a runtime package and analyzer respectively.

### Networking
- `omy.Utils.Net` moves from 1.2.1 and retains its `net9.0` target.

### Data
- `omy.Utils.Data` moves from 1.2.1 and its parser/generator build graph is validated explicitly.

### Imaging and fonts
- `omy.Utils.Imaging` and `omy.Utils.Fonts` move from 1.2.1 with their transitive product dependencies synchronized.

### Geography
- `omy.Utils.Geography` moves from 1.2.1.

### Mathematics
- `omy.Utils.Mathematics` moves from 1.2.1; existing breaking mathematics changes remain documented below. `omy.Utils.Collections` is not part of this release candidate: it is an independent, provisional NuGet package at `0.0.1`, packaged and published separately - see [provisional versioning](docs/releasing/ProvisionalVersioning.md).

### OData
- `omy.Utils.OData` moves from its published 0.0.1 and `omy.Utils.OData.Generators` moves from 0.0.1.

### Dependency injection
- Runtime and generator packages move from 1.2.1 and are treated as a synchronized runtime/analyzer pair.

### Virtual machine
- `omy.Utils.VirtualMachine` moves from 0.1.0.

### Number formatting
- `omy.Utils.NumberToString` establishes its first public baseline; the ordinal/year additions remain itemized below.

### Parser
- The six parser packages establish their first release-candidate API baselines without expanding the production support contract.

### Source generators
- All four generator packages are packaged under `analyzers/dotnet/cs`, restored by real consumers, and checked for Roslyn load errors.


### Changed — `omy.Utils.Mathematics` (BREAKING)
- **`Matrix<T>.DiagonalizeLU()` now returns a 3-tuple `(L, U, P)` instead of `(L, U)`.** The previous
  two-factor result was mathematically unable to reconstruct the original matrix whenever partial
  pivoting swapped rows (the documented `A = L·U` identity only held for inputs that happened not to
  need a pivot swap; the fix also corrected `L` itself, which previously held the product of the
  elimination operators rather than the actual multiplier matrix). The new contract is `P * A = L * U`.
  Existing call sites using a two-element deconstruction (`var (l, u) = matrix.DiagonalizeLU();`) will
  fail to compile and must be updated to `var (l, u, p) = matrix.DiagonalizeLU();`. No package version
  bump yet — tracked for the coordinated `omy.Utils.*` 2.0.0 batch release rather than an individual
  bump.
- `Solve`/`Invert` singularity checks now use a scale-aware relative pivot tolerance (derived from the
  scalar type's own machine epsilon) instead of comparing to exact zero; both gained an optional
  `relativeSingularityTolerance` parameter to override the default. A previously-accepted matrix whose
  elimination pivot is merely close to zero (relative to the matrix's magnitude) now throws
  `InvalidOperationException` instead of returning a huge/NaN result.

### Changed — `omy.Utils.Reflection` (BREAKING, v1.2.1 → 2.0.0)
- **`LibraryMapper.Emit<TInterface>` now runs in an isolated, sandboxed worker process by default**,
  instead of compiling and loading the generated mapping class directly in the calling process. Same
  method signature, different runtime behavior and requirements:
  - Host applications must call `LibraryMapper.RunWorkerIfRequested(args)` as the very first statement
    of their entry point, before any other startup logic, or `Emit<TInterface>` fails to start the worker.
  - Only interfaces whose members use JSON-representable types (primitives, `string`, enums, and
    arrays/structs made of these) can be mapped this way; `Emit<TInterface>` now throws
    `NotSupportedException` immediately for interfaces using `IntPtr`/pointers/handles or arbitrary
    reference types, which previously worked (in-process, without isolation).
  - Every call now round-trips over a named pipe (JSON serialization both ways) instead of a direct
    in-process delegate call, with a real performance cost per call.
  - The original unsandboxed behavior is preserved as `LibraryMapper.EmitInProcess<TInterface>` (and
    `EmitDllMappableClass.Emit`), gated behind `[Experimental("UTILSREFL001")]` — callers must
    explicitly acknowledge the code-injection risk documented on that method to keep using it.
- `ProcessContainerPermissions.Default` is now a fresh, immutable instance per access instead of a
  shared mutable singleton; all properties are `init`-only.

### Added — `omy.Utils.Reflection`
- `LibraryMapper.Emit<TInterface>` gains optional `loadTimeout`/`callTimeout` parameters; the isolated
  worker's Load/Call/Shutdown requests are now bounded (30s/30s/5s by default) instead of blocking
  indefinitely on a hung native call.
- `EmitWorkerPool`: opt-in sharing of a single isolated worker process across several mapped interfaces,
  trading some isolation between them for a lower per-interface process-spawn cost.
  `LibraryMapper.Emit<TInterface>` itself is unchanged (still one worker per interface by default).
- `ProcessIsolation` hardening: sandboxed child environment allowlisting (`SandboxedProcessEnvironment`,
  now applied to the Windows AppContainer worker as well as Linux/macOS), `AppContainerSandbox` Job
  Object failure handling, `PATHEXT`-aware `CommandAvailability.Exists`.
- `EmitDllMappableClass`/`LibraryMapper.Emit` reject generic interfaces and generic methods upfront with
  a clear error, instead of failing later with a cryptic Roslyn diagnostic.
- `Platform.IsMacOS` alias for `Platform.IsMacOsX`.

### Added — `omy.Utils.NumberToString`
- **Ordinaux EL** : Grec — word rules pour masculin (défaut) + `OrdinalVariants` gender=θηλυκό et gender=ουδέτερο pour 1-12, dizaines et centaines.
- **Ordinaux FI** : Finnois — word rules exhaustives pour toutes les formes (unités 1-9, exceptions 11-19, dizaines 20-90, centaines, туhat).
- **Ordinaux HI** : Hindi — suffixe `वाँ` pour 5-9 et 11+ ; exceptions explicites pour 1-4 et word rule pour 6 (छठा).
- **Ordinaux PL** : Polonais — word rules pour toutes les formes nominatif masculin singulier (unités, 11-19, dizaines, centaines, tysiąc). Pour les ordinaux composés, seul le dernier mot est transformé (limitation XML).
- **Ordinaux AR** : Arabe — exceptions masculines indéfinies pour 1-10.
- **Ordinaux WO** : Wolof — suffixe `ël` + exception 1 (`bu njëkk`).
- **FR ordinal féminin** : `ConvertOrdinal(1, "gender=feminin")` retourne "première" pour les cultures `FR-fr-ca` et `FR-be-ch` via `<OrdinalVariants>`.
- **Ordinaux RU** : nouvelles règles d'ordinaux en russe — suffixe "ый" avec `removeTrailing="ь"`, word rules pour toutes les formes irrégulières (unités, dizaines, centaines, тысяча).
- **`ConvertYear(int year)`** : nouvelle méthode pour lire une année en mots ; pour les langues configurées avec `<YearFormat>` et `<SplitRange>`, l'année est découpée en deux moitiés (ex. EN : 1984 → "nineteen eighty-four", 1900 → "nineteen hundred", 1905 → "nineteen oh five").
- **Ordinal variants**: `ConvertOrdinal(int, params string[])` — ordinals can now be inflected for gender and other dimensions using the same `"dimension=value"` syntax as `Convert`. Languages with variant ordinals: ES, IT, PT, CA, GL, HE.
- **Prefix ordinals**: `<Ordinals prefix="…">` in the XML configuration produces ordinals by prepending a fixed string to the cardinal. Used by ZH (第), JA (第), KO (제), EE (etsõ).
- **`IOrdinalLanguageSpecifics`**: new interface that can be implemented alongside `INumberToStringLanguageSpecifics` to override ordinal formation with custom logic (highest priority, falls back to XML pipeline when `TryConvertOrdinal` returns `false`).
- **`SupportsOrdinals` property** on `INumberToStringConverter`: returns `true` when the converter has any ordinal configuration (exceptions, word rules, suffix, or prefix).
- **Ordinal support** extended to: DE (German), ES (Spanish), IT (Italian), PT (Portuguese), CA (Catalan), GL (Galician), HE (Hebrew), EE (Ewe), ZH (Chinese), JA (Japanese), KO (Korean).
- **Swiss/Liechtenstein German config** (`de-CH`, `de-LI`): separate configuration without the `"ein tausend" → "tausend"` contraction used in standard German. Ordinals follow the same rules as DE with an explicit exception for 1000 → "tausendste".

### Changed — `omy.Utils.NumberToString`
- Updated `Utils.NumberToString/README.md`: corrected ordinal support matrix, added ordinal examples for DE, ES, IT, PT, CA, GL, HE, EE/ZH/JA/KO, documented `IOrdinalLanguageSpecifics`, `SupportsOrdinals`, prefix ordinals, and `<OrdinalVariants>` XML syntax.

### Changed
- Added generated C# opt-in allocation of declared parser rule locals as missing-only untyped `null` invocation-frame entries before `@init`, while preserving conservative `Parse(...)` behavior.
- Clarified parser source-coordinate documentation across `omy.Utils.Parser.Source` and the parser roadmap, including the split between runtime offsets and human-readable diagnostic/tooling locations.
- Updated the `omy.Utils` NuGet description to a concise consumer-facing summary aligned with the package README and discoverability goals.

### Added
- Added `omy.Utils.Parser.Source` as a shared source-location contracts package for `SourceCodeLocation` and `SourceCodeRange` without requiring a diagnostics dependency.
- Clarified parser runtime documentation for policy-controlled semantic predicates/actions, conservative defaults, memoization assumptions, and related diagnostics semantics.
- Corrected package casing reference from `omy.Utils.Xml` to `omy.Utils.XML` in the base package README to match the published NuGet package identifier.
- Refined consumer documentation: updated root README and getting-started guide with complete package inventory, install-first flow, and explicit consumer vs contributor requirements.
- Clarified getting-started and release documentation with csproj-derived TFM guidance, source-generator install example, and explicit CI workflow mapping.
- Added `omy.Utils.Parser` (v0.1.0): self-describing universal parser framework. Tokenizes and parses any ANTLR4 grammar at runtime without code generation. Includes `LexerEngine`, `ParserEngine`, `Antlr4GrammarConverter`, and `RuleResolver`.
- Added XML documentation (English) to all `Utils.Parser` public and private members.
- Added `PackageTags`, `PackageReadmeFile`, `RepositoryUrl`, `RepositoryType`, and `PackageProjectUrl` to `omy.Utils.Parser.csproj`.
- Added `RepositoryUrl`, `RepositoryType`, and `PackageProjectUrl` to all other packable project files.
- Added consumer-focused documentation, getting started guide, GitHub About proposal, and release process notes.
- Marked internal projects (`Utils.Expressions.CSyntax`, `Utils.Parser.VisualStudio.Worker`) as non-packable to keep NuGet metadata scope limited to published packages.
- Documented package family overview and usage in the root README and base package README.

### Packaged product-train acceptance

- Centralized the `omy.Utils` and parser-train candidate versions, made Antlr4.Common packable, embedded the DateFormula runtime configuration, and added manifest-driven package-only acceptance validation.

### Utils.IO 2.0 breaking changes

- Migrated `ReaderWriterGenerator` from `ISourceGenerator` to `IIncrementalGenerator` and made generated method identities collision-free.
- Removed the declared 1.x stream/helper signatures recorded in `eng/api-breaking-changes/2.0.0.json`; no compatibility shims are provided.
- Reader converters now require an exact return type, while base/interface writer converters use deterministic most-specific selection.
- `PartialStream` now provides synchronized position, bounds, Span, and asynchronous semantics.

### Number-to-string deterministic rules

- **Breaking:** `VariantRule` and `OrdinalVariantRule` now expose immutable signed `Priority` values; trigger tuples were replaced by `TriggerReplacementForm`.
- Canonical constraint sets, shared specificity/priority ranking, and construction-time `UNTS001`–`UNTS004` diagnostics reject unresolved intersections instead of using declaration order.
- XML `priority` attributes default to zero and cumulative variants apply in ascending specificity and priority order.

### Changed — `omy.Utils.Net` (BREAKING)
- Added exclusive protocol exchanges, fail-closed poisoned sessions, structured response exceptions, and bounded streaming POP3/NNTP payload APIs.
- Added strict SMTP paths/options, strict UTF-8 SASL, exclusive mail transactions, and bounded verified RSET recovery.
- POP3 and NNTP mandatory numeric responses are strict; NEWNEWS and `INntpArticleStore.ListNewsSinceAsync` use message IDs, and NEXT returns null only for 421.
