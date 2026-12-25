# Migrating the package family to 2.0.0-rc.1

This is a coordinated major-version release candidate. All product-train `omy.Utils*` references should be upgraded together; remove mixed 1.x, 2.0.0, and preview references among them. Internal dependencies between product-train packages are exact at `2.0.0-rc.1`. `omy.Utils.Collections` is the current exception: it is intentionally excluded from the product train and remains independently versioned at `0.0.1` - do not "fix" a mixed `omy.Utils.Collections` reference by pulling it to `2.0.0-rc.1`.

## Families

- **Core:** review the detailed [`omy.Utils` 1.2.1 audit](../api/omy.Utils-1.2.1-to-2.0.0-rc.1.md), including removed expression/number formatting APIs, enumerable overloads, nullability, and embedded DateFormula resources.
- **IO and serialization, Networking, Data, Imaging and fonts, Geography, Mathematics, OData, Dependency injection, Virtual machine, and Number formatting:** recompile against the candidate and review the generated package-specific ApiCompat report. The manifest records the verified latest stable baseline: mostly 1.2.1, OData and OData.Generators 0.0.1, VirtualMachine 0.1.0, and first-candidate baselines for unpublished packages. `omy.Utils.Collections` is not part of this candidate at all - see the note above.
- **Reflection:** compare against the latest published 1.2.1 package and account for the isolated worker behavior already documented in the changelog.
- **Parser:** these packages establish their first public candidate baseline and remain governed by the parser production support contract.
- **Source generators:** reference generators as analyzers with `ReferenceOutputAssembly="false"`; do not reference their implementation assemblies directly.

ApiCompat findings are accepted only for this coordinated major candidate and remain visible in `artifacts/reports/public-api-comparison.*`. Validate application-specific behavior before production deployment.

## Reviewed API compatibility changes

The repository-wide ApiCompat run against verified latest stable packages reports the following accepted major-version incompatibility counts: Core 132; IO 6; XML 1; Net 24; Data 3; Fonts 49; Imaging 7; Geography 23; Reflection 3; Mathematics 19; OData 10; VirtualMachine 7; OData generators 3; IO serialization generators 4; and dependency-injection generators 3. DependencyInjection runtime is binary compatible in the automated comparison. NumberToString and parser packages establish first candidate baselines. `omy.Utils.Collections` is outside the product train's `packages` array entirely, so this gate does not run against it.

Each accepted diagnostic is pinned by diagnostic ID and exact message in `eng/api-breaking-changes/2.0.0.json`. The human-review inventory in [Accepted API breaks](AcceptedApiBreaks.md) groups the exact removed or incompatible surface by package and links every acceptance back to its package section. New diagnostics, stale acceptances, and missing migration anchors all fail the gate. The counts include removed types/members and changed signatures or constraints; they are not behavioral guarantees or rename inference. The package-specific raw reports under `artifacts/api-compat` and structured `public-api-comparison.json` are the authoritative review inputs; consumers must recompile and exercise their own usage.

## Core read-only collections

The numeric classification tables under `Utils.Objects.Types` changed from mutable `Type[]` values
to immutable `IReadOnlyList<Type>` values. Use collection operations directly; for example,
`type.In(Types.Number)` may become `Types.Number.Contains(type)`. If an API specifically requires an
array, materialize an explicit copy with `Types.Number.ToArray()`.

`ConstantNumericAttribute.Values` changed from `double[]` to `IReadOnlyList<double>?`. Use `Count`
instead of `Length`, retain the existing null handling, and call `ToArray()` only when a mutable copy
is genuinely required.

<a id="utils-range-complement"></a>
## Utils.Range: Ranges&lt;T&gt; complement removed

`Ranges<T>.Complement(Ranges<T>)` and its `~` operator are removed, and `Ranges<T>` no longer
implements `System.Numerics.IBitwiseOperators<Ranges<T>, Ranges<T>, Ranges<T>>` (a prerequisite for
declaring `~`). Both members were a public stub that unconditionally threw `NotImplementedException`
in 1.x: `Ranges<T>` is only constrained by `IComparable<T>`, and `IRange<T>` carries no notion of a
domain, a minimum/maximum value, or infinite bounds, so a complement relative to "the entire domain"
cannot be computed for an arbitrary `Ranges<T>` — an empty instance would not even have a domain to
recover it from. No internal code or test in the repository called either member. `Union` (`|`),
`Intersect` (`&`), `SymmetricDifference` (`^`), and `Except` (`-`) are unaffected and remain declared
directly on `Ranges<T>` even without the `IBitwiseOperators` interface. `IntRange<T>.Complement()`
and its `~` operator are unaffected: that type's nullable endpoints explicitly represent `±∞`, so its
complement (`Except(FullRange, this)`) is well-defined and unchanged.

<a id="utils-io-serialization-2"></a>
## Utils.IO serialization and stream changes

Version 2.0 intentionally removes the legacy `StreamCopier`, `StreamValidator`, `BaseDecoderStream`, `ReadArray`, and `WriteVariableLengthString` signatures listed in the versioned API-breaking-change manifest. Consumers should migrate to the bounded/configurable overloads described by the current API documentation rather than restore 1.x shims.

`StreamCopier` now validates targets when they are registered, through any constructor, `Add`, `Insert`, or the indexer setter. Null, non-writable, self, and duplicate target references are rejected; duplicate identity is reference-based (`ReferenceEquals`), not `Equals`. After disposal the target list remains inspectable but is frozen: `CanWrite` becomes `false`, `IsReadOnly` becomes `true`, and every mutating member throws `ObjectDisposedException`. Consumers relying on the previous permissive registration or on the post-dispose list being cleared or freely mutable must update accordingly.

`BaseEncoderStream` now validates `maxDataWidth` (must be -1 or positive) and `indent` (must be non-negative) at construction, throwing `ArgumentOutOfRangeException` instead of accepting invalid values or failing later. Wrapping no longer emits a trailing separator/indent after the last line, and padding/filler characters now participate in the configured line width like any other encoded character; consumers matching wrapped output against a fixed string should re-check it. Unsupported `BaseEncoderStream` operations (`Position` setter, `Read`, `Seek`, `SetLength`) now throw `NotSupportedException` instead of `InvalidOperationException`, consistent with the stream's advertised `CanRead`/`CanSeek` capabilities.

`ReaderWriterGenerator` is now an `IIncrementalGenerator`. Generated extension methods no longer use a type's simple name: their deterministic name contains the namespace, containing types, metadata arity, and a stable FNV-1a suffix. Call sites must use the newly generated method name visible in IntelliSense.

Runtime reader converters require an exact result type. A converter returning an interface or base class is not used for a concrete `Read<T>` because it cannot guarantee `T`. Writers may use a base/interface converter; the most specific applicable registration wins and equal-specificity candidates are rejected.

`PartialStream` serializes reads, writes, position changes, seeking, and length changes through one sync/async-compatible gate. Bounds are evaluated while holding that gate, async wait and I/O honor cancellation, failed writes do not advance the logical position, and each operation restores the underlying stream position.

## omy.Utils.Net protocol clients

Use `SmtpPath` and `SmtpMailOptions` for SMTP envelopes, handle `ProtocolResponseException` for negative responses, and recreate a client after `ProtocolSessionPoisonedException`. POP3 STAT sizes are `long`; NNTP `NewNewsAsync` returns message-id strings; and `NextAsync` returns null only for response 421. Prefer the new `TextReader`/`TextWriter` streaming overloads for large payloads.

## NumberToString rule precedence

Version 2.0 removes declaration order as an implicit tie-breaker. Add `priority="100"` (or another intentional signed `xs:int` value) when compatible rules have equal canonical specificity. Ordinal variants and trigger forms select the greatest specificity and then greatest priority. Cumulative variants apply the least specific and lowest-priority rules first.

Programmatic trigger forms must migrate from `(Constraints, To)` tuples to `NumberToStringConverter.TriggerReplacementForm`. `VariantRule` and `OrdinalVariantRule` constructors accept an optional final `priority` argument. Configurations inherited through `baseOn` retain parent priorities; parent and child candidates are validated together and no implicit override occurs.

### ForcedVariants (NTS-04) — additive, with one French output correction

A configured lexical constituent (a time unit, a currency unit/subunit, a fraction
denominator term) can now force grammatical variant dimensions (e.g. gender) on the
numeric fragment it governs, without the caller supplying them — see the
"ForcedVariants" section of `Utils.NumberToString/README.md` for the full precedence
and locality contract. The new public surface is purely additive: the existing
`NumberToStringConverterOptions.TimeUnits` tuple shape and `CurrencyDefinition`'s
existing properties are unchanged; `TimeUnitForcedVariants`, `FractionForcedVariants`,
`CurrencyDefinition.UnitForcedVariants`/`SubunitForcedVariants`, and the new
`ForcedVariantSet` type default to an empty set that is behaviorally identical to
pre-2.0 output. No `AcceptedApiBreaks.md` entry is required.

The one intentional **output change** is a grammatical correction to the built-in
French time-unit configuration: `hour`/`minute`/`second` (all feminine nouns) now
declare `forceVariants="gender=feminin"`. `fr.Convert(new TimeSpan(1, 0, 0))` changes
from `"un heure"` to the grammatically correct `"une heure"`, and `fr.Convert(TimeSpan.FromHours(21))`
changes from `"vingt et un heures"` to `"vingt et une heures"`, without the caller
passing `gender=feminin` explicitly. Callers that previously worked around the defect
by passing `gender=feminin` themselves are unaffected — the explicit variant still
produces the same, now-correct, result. `fr.Convert(1)` and `fr.Convert(21)` (ordinary
cardinals, no time unit involved) remain masculine by default.

`ForcedVariantSet.Create` — introduced in this same rc, not previously published —
takes `params IEnumerable<(string Dimension, string Value)>` rather than an array-typed
`params (string, string)[]`; existing tuple-literal call sites (`Create(("gender", "feminin"))`)
are source-compatible. `ForcedVariantSet` dimension aliases (a language's declared
`localName`, e.g. French `genre`) are now canonicalized to the dimension's canonical
name before use; a forced set that mixed a canonical name and its alias for the same
dimension (previously silently inert) is now rejected deterministically.

Portuguese, Galician, Catalan, and Spanish (`PT`, `GL`, `CA`, `ES`) gain built-in
`Convert(TimeSpan)`/`Convert(TimeOnly)` support (`SupportsTimeConversion` becomes
`true`). PT/GL/CA use the same `forceVariants="gender=..."` pattern on their feminine
`hour` unit; `minute`/`second` remain masculine by default. Spanish additionally
declares a new `form` variant dimension (`standalone`/`attributive`) so its masculine
attributive numeral apocope ("uno"→"un", "veintiuno"→"veintiún") applies correctly to
both count 1 and compound counts (21, 31, …) — see the "Lexical form selection /
ForcedVariants (NTS-05)" note below. These are new capabilities, not behavior changes
to existing output.

### Lexical form selection (NTS-05) — additive

New public extension point: `ILexicalFormSelector`, `LexicalFormContext`,
`LexicalFormSet`, `DefaultLexicalFormSelector`, `LexicalFormSelectorConfiguration`,
and `NumberToStringConverter.RegisterLexicalFormSelector`/
`NumberToStringConverterOptions.TimeUnitForms`/`TimeUnitFormSelectors` — lets a
configured time unit choose among more than two named word forms (e.g. a future
Russian "час"/"часа"/"часов") via a selector resolved at most once per distinct
selector type, during configuration loading, never during `Convert(...)`. A unit may
optionally pass selector-specific settings via a structured
`<LexicalFormSelector type="..."><Configuration>...</Configuration></LexicalFormSelector>`
XML element (the core library never interprets `<Configuration>`'s content); units
needing no configuration keep using the concise `formSelector="..."` attribute.
`NumberToStringConverter.TimeUnitForms`/`TimeUnitFormSelectors` report the *effective*
state for every configured time unit (synthesized singular/plural and
`DefaultLexicalFormSelector` for units with no override). Every unit that configures no
selector uses the built-in default (today's exact singular/plural behavior), so no
existing configuration or output changes. See the "Lexical form selection" section of
`Utils.NumberToString/README.md` and `Utils.NumberToString/DONE-2026-08-25(1).md`/
`DONE-2026-08-25(2).md`. Spanish does not use this mechanism — its time-unit fix is a
`ForcedVariants` addition (see above), not a lexical-form-selector one.

<a id="omy-utils-expression-engine-etc-r1b-r1c"></a>
## Expression engine: scalar traversal, faithful reconstruction, side-effect safety and structural equality (ETC R1b/R1c)

These are behavior changes of `ExpressionTransformer`, `ExpressionSimplifier` and `ExpressionComparer`; no public signature
changed. The full record (decisions C-01, C-03, C-04, C-06, findings ETC-03 to ETC-15, measurements) is in
`Utils/TODO-2026-10-27-etc-expression-tree-coverage-roadmap.md`.

- **Faithful unary and lambda reconstruction (C-01).** Every transformer, every `ExpressionSimplifier` subclass and the
  protected `CopyExpression`/`ReplaceArguments` helpers now keep a unary operator or conversion `Method`, a typed `Throw`'s
  type, and a lambda's delegate type, name and tail-call flag. A subclass that relied on the former loss (for example a
  custom negation silently becoming the predefined one) observes the original operator again.
- **Newly traversed families (C-03).** Member access (receiver), `TypeIs`/`TypeEqual`, `New` (arguments), `NewArrayInit`/
  `NewArrayBounds` (elements or bounds) are traversed and rebuilt with their metadata; `Default` is an explicit leaf. A
  `PrepareExpression` override is called on those children (in `ExpressionVisitor` order), rules declared on those node types
  receive the prepared children, and `FinalizeExpression` receives a non-empty child list for them. `CopyExpression` applies
  its arity contract to `MemberAccess` (one child for an instance member, none for a static one).
- **Scalar substitution.** `ReplaceArguments` enters member receivers, type tests, creation arguments and array elements;
  invocations of lambdas whose body uses those families can be inlined. Binders (nested lambdas, blocks, catch, switch) are
  unchanged until R2.
- **Side-effect safety (C-06).** The simplifier no longer drops, merges, repeats or reorders an operand that is not proven
  inert: assignments and increments, throws, user methods (only an explicit allow-list of total `Math`/`MathF`/`double`/
  `float` functions is inert), property getters, constructors and allocations, custom operators, invocations, checked
  arithmetic, integer and decimal division, decimal arithmetic (overflow), array access, casts and unknown or extension
  nodes. For example `f(x) + f(x)` keeps both calls, `(v = 5) * 0` keeps the assignment, the decimal sum `2m*x + 3m*x` is no
  longer factored, and a sum keeps such terms in source order after its regrouped inert terms. Results that used to
  rely on those rewrites are now less reduced but evaluate exactly like the source.
- **Structural equality (C-04).** `ExpressionComparer` compares and hashes conditionals, invocations, type tests, defaults,
  creations (constructor, arguments, members) and array creations structurally, with the usual parameter binding; such
  trees, which were always unequal unless they were the same instance, can now be equal keys of a
  `Dictionary<Expression, …>`/`HashSet<Expression>`. Structural equality does not make two allocations or two calls
  interchangeable: the simplifier still keeps both.

## Expression engine: binding scopes, control flow and capture-avoiding substitution (ETC R2)

Behavior changes of `ExpressionTransformer`, `ExpressionSimplifier` and `ExpressionComparer`; no public signature changed.
The full record is in `Utils/TODO-2026-10-27-etc-expression-tree-coverage-roadmap.md` (§5, §9 "R2 result").

- **Newly traversed families (C-03 extended).** `Block`, `Try` (with its `CatchBlock`s), `Switch` (with its `SwitchCase`s),
  `Loop`, `Goto` and `Label` are traversed and rebuilt with their metadata (variables and their identity, explicit result
  type, handler test types and variables, filters, finally versus fault, comparison method, case and test order, label
  targets — never recreated —, jump kinds); `RuntimeVariables` keeps its variables (they must stay parameters) and
  `DebugInfo` is an explicit leaf. A `PrepareExpression` override is called on block and catch variables (which must stay
  `ParameterExpression`s, as lambda parameters already had to, otherwise `InvalidCastException`) and on every child, in
  structural order; rules declared on those node types receive the documented positional children, and
  `FinalizeExpression` receives them too. Block and catch bodies go through `PrepareExpression`, not the direct lambda-body
  descent, so a transformer whose `PrepareExpression` is the identity leaves them as they are. `CopyExpression` applies its
  arity contract to `Try`, `Switch`, `Goto`, `Label`, `RuntimeVariables` and `DebugInfo` (an explicit list of the wrong
  length throws `ArgumentException`).
- **Capture-avoiding substitution (ETC-03).** `ReplaceArguments` now replaces free occurrences inside nested lambdas,
  conversion lambdas, blocks, catch handlers, switches, loops, jumps and labels. A binder redeclaring a replaced parameter
  hides it; a binder declaration that a replacement would capture is renamed to a fresh parameter (same type, by-reference
  flag and name). Replacing a runtime variable by anything but another parameter throws `NotSupportedException` (C-07). A
  quoted expression is still never entered (C-05, kept in R4 whatever `SimplifyQuotedExpressions`).
- **Invocation inlining.** Lambda invocations whose bodies contain nested lambdas, blocks, catch handlers or switches can be
  inlined when the analysis proves it safe (same argument eligibility as before: constants, defaults and parameter reads);
  a variable argument read inside a nested closure, after an effect, or bodies with loops, jumps, labels, runtime variables
  or quotes still keep the invocation.
- **Structural equality and hashing.** `ExpressionComparer` compares the families above with a lexical binding model:
  block and catch variables are bound by position (alpha-equivalence), labels by a bijection per lambda body (names never
  count); debug information is not semantic. Two such trees, always unequal before unless they were the same instance, can
  now be equal keys of a `Dictionary<Expression, …>`/`HashSet<Expression>`. Structural equality still does not make two
  blocks, tries, switches or loops interchangeable: the simplifier treats them as observable and keeps every evaluation.
- **Canonical ordering.** Block and catch variables are bound scopes for the simplifier's canonical ordering, so block-local
  terms are ordered by binding position (for example `{ u = …; v = …; v + u }` now simplifies its last statement to `u + v`).
- **Validation of shared DAGs.** The input validation of every expression operation no longer unfolds a shared subtree
  once per use when the node limit is above 65,536: a heavily shared DAG (for example `e = e + e` repeated 40 times) used
  to make a call with `ExpressionResourceLimits.Unlimited` or a very high `MaxNodes` run practically forever; it is now
  decided in linear time (and not validated at all under `Unlimited`, which cannot refuse anything). The default limits,
  the counted quantities (logical occurrences, depth) and the refusal kinds are unchanged; the observed value of such a
  refusal is now the exact (saturated) count, and when a large input exceeds both limits the reported kind may be `Depth`
  where it was `Nodes`.

## Expression engine: initializers and index accesses (ETC R3)

Behavior changes of `ExpressionTransformer`, `ExpressionSimplifier` and `ExpressionComparer`; no public signature changed.
The full record is in `Utils/TODO-2026-10-27-etc-expression-tree-coverage-roadmap.md` (§9 "R3 result").

- **Newly traversed families (C-03 extended).** `MemberInit` (with its `MemberAssignment`, `MemberMemberBinding` and
  `MemberListBinding` bindings), `ListInit` (with its `ElementInit`s) and `Index` (array element or indexer) are traversed
  and rebuilt with their metadata: constructor, members, binding kinds, binding and initializer order, the exact `Add`
  method of every initializer (never rediscovered from the argument types), the indexer, the type, and the writability of
  an index access used as an assignment target. A `PrepareExpression` override is called on the creation (which must stay a
  `NewExpression`, otherwise `InvalidCastException`), on every binding value and initializer argument, and on the receiver
  and arguments of an index access, in structural order. Rules declared on those node types and `FinalizeExpression`
  receive the flattened positional children: the creation, then the expressions of the bindings in declaration order (a
  nested member binding contributes its own bindings' expressions, a list binding its initializers' arguments); the
  creation, then the initializers' arguments; the receiver (when present), then the index arguments. A transformer whose
  `PrepareExpression` is the identity leaves these children as they are. `CopyExpression` applies its arity contract to the
  three families: a list of the wrong length, a first child that is not a `NewExpression` of the same type, a value that
  does not fit its member, an argument that does not fit its `Add` method, or an index access that would change type throws
  `ArgumentException`. No constructor, setter, getter, `Add` method or indexer accessor is ever run by the engine.
- **Substitution.** `ReplaceArguments` replaces free occurrences inside binding values, nested bindings, `Add` arguments, and
  the receiver and arguments of index accesses, with the capture-avoiding rules of R2 (these families declare nothing).
- **Invocation inlining.** Lambda invocations whose bodies contain initializations or index accesses can be inlined when the
  analysis proves it safe (same argument eligibility as before). Every setter, getter, `Add` call and indexer accessor
  counts as user code, so a variable argument read after one of them keeps the invocation.
- **Structural equality, hashing and canonical keys.** `ExpressionComparer` compares and hashes the three families
  structurally (creation, bindings in order with their kind and member, initializers in order with their `Add` method,
  indexer, receiver, arguments), with the usual parameter binding; two such trees, always unequal before unless they were
  the same instance, can now be equal keys of a `Dictionary<Expression, …>`/`HashSet<Expression>`. Structural equality does
  not make two initializations or two indexer reads interchangeable: the simplifier treats them as observable and keeps
  every construction, assignment, `Add` call and access, in order.

## Expression engine: dynamic operations, extension nodes, quoted expressions and lambda copies (ETC R4)

Behavior changes of `ExpressionTransformer`, `ExpressionSimplifier` and `ExpressionComparer`, and one new public property,
`ExpressionSimplifier.SimplifyQuotedExpressions`. The full record is in
`Utils/TODO-2026-10-27-etc-expression-tree-coverage-roadmap.md` (§9 "R4 result").

- **Quoted expressions are no longer simplified by default (C-05).** Before R4, every simplifier rewrote the lambda inside a
  `Quote` node (`Quote(x => x * 1)` became `Quote(x => x)`), although a quote is data for its consumer (a query provider, a
  translator). A quote is now a strict boundary of `ExpressionSimplifier`: the very same `Quote` instance is kept wherever it
  appears, no rule (built-in or declared by a derived simplifier on `ExpressionType.Quote`) runs on it, and
  `FinalizeExpression` does not receive it. To keep the previous rewriting, opt in when creating the simplifier:

  ```csharp
  var simplifier = new ExpressionSimplifier
  {
      SimplifyQuotedExpressions = true
  };
  ```

  The quoted lambda is then simplified like any lambda (delegate type, name, tail call, parameters, labels and captured
  variables kept). The property is init-only: an instance applies one policy to every call, nested or concurrent. The
  option never changes substitution (`ReplaceArguments` and invocation inlining never enter a quote) nor
  `ExpressionTransformer` subclasses that are not simplifiers, which keep traversing quotes. Because the public
  `ExpressionComparer` simplifies with the default policy, `Equals(Quote(x => x * 1), Quote(x => x))` is now `false`; two
  structurally equal quotes are still equal.
- **Dynamic operations are traversed (C-03 extended).** The arguments of a `DynamicExpression` are prepared in order (a
  `PrepareExpression` override is called on each), passed to rules and `FinalizeExpression` as positional children, and the
  node is rebuilt through `DynamicExpression.Update`: the same binder instance and the exact delegate type are kept; the
  binder is never invoked and no call site is created. `CopyExpression` applies its arity contract (a wrong number of
  children, or an argument that does not fit the delegate, throws `ArgumentException`). `ReplaceArguments` substitutes inside
  the arguments. `ExpressionComparer` compares dynamic operations structurally: the binder by identity (its own `Equals` and
  `GetHashCode` are never called; two binder instances are never equal), the delegate type, then the arguments in order. A
  dynamic operation stays observable for the simplifier: it is never cancelled, merged, dropped or reordered.
- **Extension nodes are strictly opaque.** A node of a class outside the framework expression object model (any user
  subclass of `Expression`) is recognized by type tests only. The engine never reads its `NodeType` or `Type`, never calls
  `CanReduce`, `Reduce`, `VisitChildren`, `Accept`, `Equals`, `GetHashCode` or `ToString`. Consequences for subclasses:
  **no rule runs on an extension node any more**, not even a rule declared on `ExpressionType.Extension` or a wildcard rule
  (rule dispatch had to read the virtual `NodeType`); handle your own node types in a `FinalizeExpression` override, which
  still receives them with an empty child list. `CopyExpression` keeps an extension node for an empty child list and throws
  `ArgumentException` for any other list (it used to ignore the list). `ExpressionComparer` equates an extension node only
  with itself (under binders that bind the same declarations) and hashes it by identity: two distinct instances are never
  equal, and their hash no longer depends on `NodeType`/`Type`. Framework factories rebuilding a supported parent of an
  extension node (for example `Expression.Add` when its other operand changed) still read the node's `Type` and `NodeType`,
  as when the tree was built.
- **`CopyExpression` of a lambda (C-02 completed).** The positional children of a lambda are its parameter declarations, in
  order (the list `FinalizeExpression` receives; the body is never a child). The same declarations keep the node; other
  parameters of the same types and by-reference flags alpha-rename it (capture-avoiding; delegate type, name and tail call
  kept); a wrong length, a node that is not a parameter, another type or by-reference flag, a duplicate, a renaming that would
  capture a free variable of the body, or one that cannot reach an occurrence inside a quote or an extension node throws
  `ArgumentException`. It used to return the lambda unchanged whatever the list.

## Expression engine: closure-audit corrections (after ETC R4)

- **Invocations writing through a value-type parameter are no longer inlined (AUD-01).** A parameter of a structure type is
  a copy of its argument. When the invoked lambda assigns or increments a field or an indexer element of that parameter,
  passes such a field by reference, or calls a mutating method, getter or indexer of a non-`readonly` structure on it, the
  simplifier now keeps the invocation. It used to substitute the argument, so the write reached the caller's variable (or a
  constant's temporary) and `Simplify` changed the result. Reads, `readonly` members, `readonly` structures (every primitive
  numeric type, `decimal`, `DateTime`…) and writes through a reference-type parameter are still inlined.
- **Dynamic operations no longer block lambda copies (AUD-02).** The free-variable walk treated a `DynamicExpression` as an
  opaque extension node: `CopyExpression` refused to alpha-rename a lambda whose body holds a dynamic operation, and the
  substitution renamed declarations a replacement holding one did not mention. The walk now enters the arguments of a
  dynamic operation (never its binder).
- **Factoring a difference by 1 no longer loops (AUD-03, S5 P17).** `Simplify(c * (y - 1))`, `c * (1 - y)` with `c` other
  than ±1, `(1 - y) / (1 / y)` and `a * x + (1 - a) * x` used to fail with a stack overflow, then (since the resource limits)
  with an `ExpressionResourceLimitException` of kind `Stack`. They now return a simplified tree. The forms that held a
  spurious factor 1 change: `y - 1` gives `(0 - 1) + y` (like `y - 2` gives `(0 - 2) + y`) instead of `(y - 1) * 1`,
  `1 - y` gives `1 + (0 - y)` instead of `(1 - y) * 1`; the values are unchanged.

## Expression engine: decimal division exceptions (S5 P18b)

Behavior changes of `ExpressionSimplifier` (and of `ExpressionComparer`, which simplifies first); no public signature changed.
Both restore the C-06 promise that an exception the evaluation can raise is kept. The record is in
`Utils/TODO-2026-11-04-s5-simplifier-deep-audit.md` (S5A-03, S5A-13).

- **Nested decimal divisions are no longer reassociated (S5A-03).** `1m / (b / 3m)`, `a / (b / 3m)` and `(a / 0.5m) / b` are
  kept as written. They used to become `3m / b`, `(3m * a) / b` and `a / (0.5m * b)`, which underflow or overflow at other
  inputs than the source: the rewrite removed a `DivideByZeroException` (`b = 1e-28`), or added one or an `OverflowException`.
  `double` and `float` nested divisions are still reassociated (IEEE division never throws).
- **A decimal division by a constant of magnitude below 1 may throw (S5A-13).** `a / 0.5m` (likewise a remainder) is no longer
  treated as unable to throw: it overflows near `decimal.MaxValue`. Rewrites that would drop, merge or move it are skipped, so
  `(a / 0.5m) - (a / 0.5m)` is kept and still throws `OverflowException` at `a = decimal.MaxValue` instead of returning `0`. A
  constant divisor of magnitude 1 or more (`a / 2m`, `a / -1m`) is still inert.

## Expression engine: `double.Round` overloads (S5A-02)

Bug fix of `ExpressionSimplifier` (and of `ExpressionComparer`, which simplifies first); no public signature changed.
`double.Round(x, digits)`, `double.Round(x, mode)` and `double.Round(x, digits, mode)` used to make `Simplify` throw
`InvalidOperationException` ("The method Round could not be located on System.Double"); they are now kept with their own method
and arguments (the arguments are still simplified, none is converted to `double`). The other `double` calls the conversion rules
match, `double.Round(x)` included, are unchanged. A derived simplifier calling a `*ConversionMath` rule directly with a source
node that is not a `double` call keeps the historical lookup and its exception. The record is in
`Utils/TODO-2026-11-04-s5-simplifier-deep-audit.md` (re-audit of 2026-11-18).

## Expression engine: arithmetic exceptions deferred to evaluation (S5A-04)

Intentional behavior change of `ExpressionSimplifier` (and of `ExpressionComparer`, which simplifies first), under **every**
policy (`ExpressionSimplifierOptions.Default` and any explicit one); no public signature and no option changed. Constant folding
no longer evaluates an arithmetic operation that throws:

- An integral or `decimal` division by a constant zero (`i / 0`, `1 / 0`, `1m / 0m`), `int.MinValue / -1`, `long.MinValue / -1`
  and a `decimal` addition, subtraction, multiplication or division that overflows (`decimal.MaxValue * 2m`) used to make
  `Simplify` throw `DivideByZeroException` or `OverflowException` (wrapped in `TargetInvocationException` when raised by a rule).
  `Simplify` now returns, and the failing operation stays in the tree, with its operator, method, type and place: it raises the
  same exception when, and only if, it is evaluated.
- The exception therefore moves back from simplification time to evaluation time. A node the source never evaluates (a branch
  of `?:`, the right operand of `&&`, `||` or `??`, a switch case or default, a caught try body, a catch body, a filter, an
  uninvoked lambda) no longer makes simplification fail; a node that is always evaluated throws when the compiled tree runs.
- Code that relied on `Simplify` to detect such trees must now compile and evaluate them, or inspect the result.
- Unchanged: successful folds (same constant, type and bits), IEEE-754 folds (`float`, `double`), and every exception that is
  not an arithmetic exception of a fold: invalid engine usage (`ArgumentException`, `InvalidOperationException`), resource
  limits (`ExpressionResourceLimitException`, the execution-stack guard), user code (custom operators, conversions, methods,
  extension nodes, the `Equals` of an opaque constant the comparer calls) and derived simplifiers' own rules.
- Derived simplifiers calling `DivideWithZeroOrOne`, `AdditionOfConstants`, `SubstractionOfConstants`,
  `MultiplicationOfConstants` or `DivisionOfConstants` directly receive `null` (declined) instead of the exception.

The record is in `Utils/TODO-2026-11-04-s5-simplifier-deep-audit.md` (S5A-04, disposition of 2026-11-18) and
`docs/expressions/SimplificationPolicies.md` §2.3.

## Expression engine: negated dividend of a signed integral division (C3A-01, C-09)

Behavior change of `ExpressionSimplifier` (and of `ExpressionComparer`); no public signature changed. `(-t) / u` is kept as
written for `short`, `int` and `long` instead of becoming `-(t / u)`, which returned the opposite quotient when `t` evaluates
to `MinValue` (`int.MinValue / 2`: `1073741824` instead of `-1073741824`). The mirror `t / (-u)` was already kept for these
types (C-06). `float`, `double` and `decimal` still give `-(t / u)`. The record is in
`docs/expressions/ArchitectureC-Audit.md` §8.5.

## Expression engine: orientation of factorings and negated sums (K/N/F)

Behavior change of `ExpressionSimplifier` (and of `ExpressionComparer`, which simplifies first); no public signature and no option
changed. Some simplified trees have another, equivalent shape:

- A numeric factor is extracted as its magnitude, then takes the sign left outside: `-2*x + -2*y` still gives `-2 * (x + y)`, and
  `(-2*x) - (-2*y)` gives `2 * ((0 - x) + y)` instead of `-2 * ((0 - y) + x)`.
- A factored product of a sum holding both signs is an added term: `a - 2*(c - d)` gives `a + (2 * ((0 - c) + d))`, and
  `-(2 * (c - d))` gives `2 * ((0 - c) + d)`.
- The negation of a sum holding a subtracted term is distributed: `-(x - y)`, `-1 * (x - y)` and `(-q) - (d - 2*c)` give flat sums
  (`(0 - x) + y`); a negated sum of added terms (`-(x + y)`) is kept.
- A small factored coefficient of added terms is ordered and merged at once: `a*s + b*s + c*s` gives `s * (a + (b + c))`.

Code that compares simplified trees by their text or structure may need new expected values; the values computed are the same
(signed zeros apart, the S3 latitude). The record is in `docs/expressions/SimplifierFlatten.md` §26.

Products of opposite sum factors (F3) are merged as well: `(4 * (y - x)) + (2 * (x - y))` gives `2 * ((0 - x) + y)` and
`x*(x - 1) + x*(1 - x)` gives `0`, where 1.x kept both terms; `((q - t) - t) + t` with `t = 2*(x - y)` gives the structure of
`q - t` again. `ExpressionComparer` does not identify such a source with its merged result (its own simplification merges
nothing, as for the binary finishing): compare simplified trees. The record is in `docs/expressions/SimplifierFlatten.md` §27.

## Expression engine: dual sign convention (mission DUAL)

Behavior change of `ExpressionSimplifier` (and of `ExpressionComparer`, which simplifies first); no public signature and no option
changed. Inside a simplified sum, the sign of a subtracted product with a numeric coefficient is carried by the coefficient:

- `a - 2*x` gives `a + (-2 * x)` (1.x: `a + (0 - (2 * x))`); `a - (-2*x)` gives `a + (2 * x)`; `a + -(2*x)` and `a + (-2)*x` give the
  same tree; `0 - 2*x` gives `-2 * x` (1.x: `-(2 * x)`). A chain of subtracted products is a chain of added products with negative
  coefficients, in the order of the magnitudes: `x - 3*y - 4*z` gives `x + ((-3 * y) + (-4 * z))` (1.x:
  `x + ((0 - (3 * y)) + (0 - (4 * z)))`).
- Terms without such a coefficient keep their form (`a - x` gives `(0 - x) + a`, `a - x/y` keeps `0 - (x / y)`); so do `decimal`,
  unsigned, nullable and checked products, custom operators, and terms that call user code or may throw.
- The constant of a lone product or quotient carries its sign too, as `-(4)` gives `-4`: `-(2*x)` gives `-2 * x`, `-(-2*x)` gives `2 * x`,
  `-(x/2)` gives `x / -2`, `-(3/x)` gives `-3 / x`, and `a - x/2` gives `a + (x / -2)` (1.x: the negation, or `0 - (x / 2)`), for `decimal`
  as well. Without a constant the negation keeps its place (`-(x*y)`, `-(x/y)`). See `docs/expressions/SimplifierFlatten.md` §45.1.
- A sum whose terms all carry their sign in a coefficient is no longer rebuilt as a negated sum: `-(3*x) - 4*y` gives
  `(-3 * x) + (-4 * y)` (1.x: `-((3 * x) + (4 * y))`).
- A class derived from `ExpressionSimplifier` keeps the 1.x additive forms (`0 - (2 * x)`).
- A tree holding a constant whose comparison may call user code (a value of a type overriding `Equals` or `GetHashCode`, a record,
  a structure other than a primitive, a numeric-like or convertible reference type) keeps the 1.x additive forms, nested and re-entrant simplifications included, so the calls of
  that constant's `Equals` during a simplification are exactly those of 1.x (number, order, receiver, argument, exception). A
  closure or a plain `object` constant is not user code and takes the new forms.

The values, types, exceptions and evaluation order are unchanged (bit for bit on `float` and `double`, modular on the integers).
Code that compares simplified trees by their text or structure may need new expected values, and the public comparer now
identifies sums that differ only by the placement of such a sign (`x + (-2 * y)` and `x + -(2 * y)`). The record is in
`docs/expressions/SimplifierFlatten.md` §29.

## Expression engine: injectable transformation tracing (additive)

New public API in `Utils.Expressions`, without behavior change for code that does not use it: `ExpressionTransformTracing`
(`Begin(tracer, detail)` opens a disposable `ExpressionTraceScope`), `IExpressionTransformTracer`,
`ExpressionTransformEvent` and its enumerations, `ExpressionTransformRuleInfo`, the bounded `ExpressionTraceCollector`,
`ExpressionTraceFormatter`, `ExpressionTraceExporter` (indented text, JSON) and `ExpressionTraceCycleAnalyzer`. The full
record is in `Utils/TODO-2026-10-27-etc-expression-tree-coverage-roadmap.md` (§9 "Engine tracing").

- A scope is ambient per execution context (`AsyncLocal`): it traces the operations started inside it, on this flow and in
  the tasks it starts, never concurrent operations elsewhere, and never through a field of a shared simplifier. It is read
  once per outermost operation; an operation running when the scope is disposed keeps reporting to it until it returns.
- Tracing never changes a result, the work performed (transformation and structural visits are identical) or the
  exception thrown. One visible difference: an exception leaving a **traced** outermost operation is rethrown with
  `ExceptionDispatchInfo`, so its stack trace carries the "End of stack trace from previous location" marker.
- A tracer that throws is detached (`ExpressionTraceScope.TracerException`), and a tracer cannot call the engine from its
  callback (the call throws `InvalidOperationException` before it starts, which detaches the tracer). Export and analyze
  the events outside the callback.
- Events whose delivery is deferred (the stack was too short to call the tracer, typically while a stack refusal unwinds)
  wait in a bounded list; beyond it they are dropped and counted on `ExpressionTraceScope.UndeliveredEvents`, leaving a gap
  in the sequence numbers. The resource refusal and the root failure are always kept.

## Expression engine: simplification policies consumed (S5 P18 Architecture C)

`ExpressionSimplifier.Options` (Architecture B) had no effect; it is now consumed by the zero and one identities. No public
signature changed, and the default policy (`ExpressionSimplifierOptions.Default`, or any equal value) gives exactly the previous
results, so code that does not set `Options` is unaffected, and so is `ExpressionComparer.Default`.

- Under any other policy, `F() * 1`, `F() / 1`, `0 - F()`, `F() ^ 1`, `F() * -1` and similar identities apply even when the
  operand is not inert (they change no evaluation), and `t * 0`, `0 * t`, `0 / t`, `t ^ 0`, `0 ^ t`, `1 ^ t` drop `t` when the
  policy lets its evaluation be discarded (for example a partial integer division without arithmetic preservation, a
  `[Deterministic]` method under `TrustDeclarations` without user-code preservation). Unknown code and side effects are never
  dropped. Code that set a non-default `Options` while it had no effect now gets these rewrites.
- An integral or `decimal` division of a non-inert operand by a constant zero no longer throws while simplifying under such a
  policy (it is left to the evaluation); under the default it never reached the rule.
- Rules declared by a derived simplifier are unaffected (they keep the historical admission).

## Expression engine: `NaN` fold policy (mission NAN)

A new axis, `ExpressionSimplifierOptions.NaNFoldingMode` (`ExpressionNaNFoldingMode`: `Conservative`, the default,
`Mathematical`, `Aggressive`), decides how far the `NaN` fold may drop the operand a `NaN` absorbs. It is additive: no signature
changed. One behavior of the default changes on purpose:

- **Default (`Conservative`).** An ordinary `double`/`float` `+ - * /` with a `NaN` operand, or an ordinary sum or product holding a
  `NaN` term, now folds whenever the absorbed operands may be discarded under the other axes of the policy, not only when the
  historical whitelist accepted them: `NaN + x ^ y`, `NaN + Math.Sin(x)`, `NaN * (double)i`, `NaN + checked(x + x)`, a clock read
  or a block over local variables now give `NaN`, at the first call (reassociations and rebuilt nodes included: `NaN - (10 + R)`
  needed up to five calls). Side effects, unknown code and preserved exceptions are still kept, with their order. A `NaN`
  produced by the simplification (`0 / 0`, `Infinity - Infinity`, `0 * Infinity`) propagates the same way before a symbolic
  identity can hide it (`0 ^ (x^-2 + (-1)^0.5)` now gives `NaN`, the source's value, instead of `0`). `ExpressionComparer.Default`
  follows the default: `NaN + Math.Sin(x)` now equals `NaN` for it, and hashes accordingly.
- **`Mathematical`** also drops admissible deterministic functions that may throw (trusted partial functions such as
  `Math.Round(x, digits)`; `[Deterministic]` methods under `TrustDeclarations`), whatever `ExceptionPreservation` says, but never
  their observable or throwing arguments, a possibly null receiver, side effects or unknown code.
- **`Aggressive`** drops whatever a `NaN` absorbs, including side effects, assignments, unknown calls, allocations and every
  exception: the simplified tree is no longer behaviorally equivalent to its source when it runs. The engine still runs no user
  code while simplifying and keeps its resource limits.
- Changing only `NaNFoldingMode` does not change the admission of any other rule (the instance keeps the historical admission);
  `AggressiveSimplification` keeps its contract. A power is never folded (`NaN ^ 0` is `1`).

<a id="omy-utils-fonts-2"></a>
## Expression engine: factored coefficients finished in one call (mission SIGN-P3)

Behavior change of the built-in `ExpressionSimplifier`; no public signature and no option changed.

- When a binary factoring builds a coefficient whose two terms are products sharing a further factor, that factor is extracted in the
  same call: `2 * (z * (1 + x)) - 2 * (z * x)` gives `2 * z` and `(2 * (y * (a + b))) + (2 * (y * (c + d)))` gives
  `2 * (y * (a + (b + (c + d))))`. A first call used to return the partially factored form (`2 * ((0 - (z * x)) + (z * (1 + x)))`) and
  only a second call reached the result. Code that compares the result of one call structurally may see the finished form, which is the
  form the second call already gave.
- Built-in simplifier only, inert operands only, `short`, `int`, `long`, `float`, `double` (never `decimal`), coefficient pairs of at
  most 32 nodes and at most four nested factors; pairs of opposite sum factors are left to the F3 merge, and operations that can run user
  code keep the previous result. Values are those of the previous second call (the same factoring).

## Expression engine: opposite coefficients factored (mission SIGN-P1)

Behavior change of the built-in `ExpressionSimplifier`; no public signature and no option changed.

- A sum of two products whose direct coefficients are exact opposites is factored like the equivalent difference:
  `(-2 * x) + 2 * (1 + x)` gives `2`, `(-2 * (x + y)) + 2 * (x + z)` gives `2 * ((0 - y) + z)`, `a + (-2 * x) + 2 * (y / z)` gives
  `a + (2 * ((0 - x) + (y / z)))`. These sources kept their unfactored sum before; `-(2 * x) + 2 * (1 + x)` and `2 * (1 + x) - 2 * x`
  already gave `2`. Code that compares simplified trees structurally may see the factored form.
- Same domain as the dual sign convention (`short`, `int`, `long`, `float`, `double`; ordinary unchecked products; no `decimal`,
  unsigned, nullable, checked or custom operator), inert operands only; derived simplifiers and operations that can run user code keep
  the previous result. Floating-point values are those of the equivalent difference (the reassociation latitude of the
  symbolic-equivalence contract, as before for that difference).
## Expression engine: algebraic decisions without user equality (mission OCE-I)

Behavior change of `ExpressionSimplifier`; `ExpressionComparer` keeps its public behavior. No public signature and no option
changed.

- The algebraic decisions of a simplification (merging, cancelling and factoring equal terms, `t + (-t)`, the bases of a power,
  `sin²(x) + cos²(x)` and `sin(x) / cos(x)`) no longer call the `Equals` or `GetHashCode` of constant values. Two opaque constants
  (a value that is not a native number, `null`, a `string`, a `bool`, a `char` or an enumeration value) are the same value for these
  decisions only when they are the same object. Two objects equal by their own `Equals` (a business equality comparing an
  identifier, a record, a boxed integer or `decimal` in two distinct boxes) are two values: `m1.Value - m2.Value` with `m1.Equals(m2)`
  but different values was simplified to `0` in 1.x, it now keeps the difference; `x * m1.Value + x * m2.Value`,
  `m1.Value * m2.Value`, `sin²(m1.Value) + cos²(m2.Value)` likewise keep their value. Reads of one object still merge.
- Consequently a simplification no longer runs that code: a throwing, stateful, logging or re-entrant `Equals` of a constant is not
  called while simplifying, and its exception no longer comes out of `Simplify` (nothing is swallowed: the call is not made). The
  1.x number and order of those calls are not kept.
- The trees of a sum holding such a constant now take the forms of the dual sign convention like any other sum (`x - 3*y` gives
  `x + (-3 * y)`); the 1.x additive forms are kept only when the tree holds code a simplification may still run: a numeric-like or
  convertible value (`IConvertible`, `INumber<T>`), a reflection object that is not the runtime's, an extension node.
- A node whose metadata (method, member, constructor, indexer, `Type`) is a user reflection object is never treated as equal to
  another one in those decisions, even when it is the same object.
- `ExpressionComparer.Default.Equals` and `GetHashCode`, `ExpressionComparer.Create(...)` and `ExpressionUtils.Equals` are unchanged:
  they still simplify their operands with the 1.x relation and compare and hash constants with their own `Equals` and
  `GetHashCode` (so `Equals(m1.Value - m2.Value, 0)` is still `true`). That relation is a comparison, not a proof that two trees can
  replace each other. A public `Simplify` called from a constant's `Equals` during a public comparison is a simplification and
  follows the new behavior.

Values, types, exceptions of the evaluation and evaluation order are unchanged or corrected (the 42 wrong cases of the audit matrix
are fixed). The record is in `docs/expressions/SimplifierFlatten.md` §31 and `docs/expressions/OpaqueConstantEqualityArchitecture.md`
§13.

## Expression engine: `ExpressionOptimiser` safety audit (A10-C)

Behavior changes of `ExpressionOptimiser`; one additive constructor `ExpressionOptimiser(ExpressionResourceLimits)` and the
property `ResourceLimits`. The full record (rule matrix, reproducers, limits) is in `docs/expressions/ExpressionOptimiser.md`.

- **Only exact identities.** `x * 0 -> 0` applies only to non-lifted integral products whose dropped operand is proven
  discardable (`F() * 0`, `(v = 5) * 0`, `(10 / i) * 0` are kept; lifted, `float`/`double` and `decimal` products by zero are
  kept). `x + 0`, `x - 0`, `x * 1`, `x / 1` and `-(-x)` no longer remove a custom operator method, and `x + 0.0` is kept
  (`-0.0 + 0.0` is `+0.0`): use `x + (-0.0)` or `x - 0.0`, which are removed. `decimal` identities are no longer applied.
- **Exact result types.** A rewritten node always has the type of its source: `bool?` short circuits, explicitly typed
  conditionals and blocks, and blocks ending with `Empty()` keep their type (some of them threw or changed the enclosing
  lambda before).
- **Opaque and dynamic nodes, quotes.** Extension nodes are passed through without any call into them; a dynamic
  operation stays a `DynamicExpression` (it was reduced to a call-site invocation); a quoted expression is not rewritten.
- **Resource limits.** `new ExpressionOptimiser()` validates its input against `ExpressionResourceLimits.Default` (depth 512,
  50,000 logical nodes) and counts its work: a larger trusted tree needs
  `new ExpressionOptimiser(ExpressionResourceLimits.Unlimited)`. A hostile input ends with an
  `ExpressionResourceLimitException` instead of a stack overflow.

## Utils.Fonts hostile-font parsing hardening

`TrueTypeFont.ParseFont`/`ParseFontAsync` now accept an optional `TrueTypeFontParsingOptions`
governing a `FontValidationMode` (`Strict`, the default, or `Permissive`), explicit resource limits
(font/table size, table count, `cmap` subtable count, composite-glyph depth/component/point
budgets), and stream-ownership (`LeaveOpen`). Strict mode rejects any structural anomaly by throwing
`FontParseException`; permissive mode records `FontDiagnostic`s on `TrueTypeFont.Diagnostics` and
continues whenever doing so remains memory-safe -- resource-limit violations always throw in both
modes. Fonts that previously loaded silently despite duplicate table tags, checksum mismatches,
malformed `cmap` subtables, or out-of-range composite glyph references now fail fast by default;
pass `FontValidationMode.Permissive` to restore a best-effort parse. `TrueTypeFontParsingOptions.MaximumFontBytes`
defaults to 64 MiB and cannot be configured above `uint.MaxValue` (4 GiB) -- SFNT table
offsets/lengths are themselves unsigned 32-bit fields, so this library never supports a larger font
regardless of this setting; a value above that ceiling throws `ArgumentOutOfRangeException`
immediately when constructing the options.

Several `short`-typed members were widened to their correct unsigned/wider wire type and are 2.0
breaks requiring recompilation: see the "Second audit pass" entry under
[`omy.Utils.Fonts`](AcceptedApiBreaks.md#omy-utils-fonts) for the full list, including the
`GlyphCompound.getGlyphIndex` → `GetGlyphIndex` rename and the `CmapTable.CMaps`/
`GlyphCompound.Instructions` immutability changes. This also includes `CmapSubtable.PlatformID` and
`PlatformSpecificID`, which now use `ushort` to match their unsigned 16-bit wire fields.

The static `FontSupport` name, charset, and encoding tables now expose `IReadOnlyList<string>` or
`IReadOnlyList<int>` rather than mutable arrays. Continue to use indexing and enumeration, replace
`Length` with `Count`, and make any required mutable copy explicit, for example:

```csharp
var copy = FontSupport.StdNames.ToArray();
```

<a id="omy-utils-parser-resource-limits"></a>
## Utils.Parser: resource limits and stack guards (S-06)

Tokenization, parsing and parse-tree compilation now run under `ParserResourceLimits.Default` and an always-on
execution-stack guard. Inputs that stay within the limits are parsed exactly as before (same tokens, trees, spans and
diagnostics). Inputs that exceed them, which previously ended the process with a stack overflow (deep nesting) or ran
unbounded work, now throw `ParserResourceLimitException`; it derives from `InvalidOperationException`, is never an
`ErrorNode`, and names the exceeded `Kind`, the `Phase` (`Lexer`, `Parser`, `TreeCompilation`), the configured `Limit`,
the attempted value (`Observed`) and the input `Offset`. Callers of `CompiledGrammar.Parse`, generated `Parse` methods,
`Antlr4GrammarConverter` and the CSyntax/VBSyntax front ends that must handle hostile input should catch it next to
their existing syntax-error handling.

Trusted callers that need larger inputs construct their engines with explicit limits, for example
`new CompiledGrammar(XGrammar.Build(), ParserRuntimeFeaturePolicy.Default, ParserResourceLimits.Unlimited)` or
`ParserResourceLimits.Default with { MaxParseDepth = 10_000 }`; the stack guard cannot be disabled. The engines also
release their registry state when each parse ends. No existing signature changed. Defaults and measurements:
`docs/parser/ParserResourceSafety.md`.

<a id="omy-utils-parser-concurrent-compiled-grammar"></a>
## Utils.Parser: concurrent use of a shared `CompiledGrammar` (issue #709)

`CompiledGrammar.Parse` and `CompiledGrammar.Tokenize` now run every call on a private `LexerEngine` / `ParserEngine`
pair, over grammar-invariant tables prepared once by the constructor. One `CompiledGrammar` (including the generated
static `XGrammar.Grammar`, `XGrammar.Parse` and `XGrammar.Tokenize` facades and the CSyntax/VBSyntax front ends) can
therefore be shared by concurrent and re-entrant calls under `ParserRuntimeFeaturePolicy.Default`; callers that
serialized access with a lock or created one grammar per thread only to work around the defect can drop that
workaround. Sequential results are unchanged and no signature changed.

Still caller-owned: a policy whose components keep mutable state (`StackParserRuleInvocationFrameManager`, a recording
`IParserRuntimeObserver`, a policy returned by a generated `CreateRuntimePolicy(executionContext)`), the execution
context passed to `ParseWithEmbeddedCode(input, executionContext)`, and directly constructed `LexerEngine` /
`ParserEngine` instances. Use one of each per concurrent operation unless you make them thread-safe yourself.
`ParseWithEmbeddedCode(string)` already creates a fresh context per call. Details: `docs/parser/RuntimeStateOwnership.md`
(ownership table) and `docs/parser/ParserResourceSafety.md` section 7.

<a id="omy-utils-expressions-operator-chains"></a>
## Utils.Expressions.CSyntax / VBSyntax: binary operator chains (issue #711)

Binary operator chains of three or more operands now fold left-associatively in both compilers, with each operator
applied to the operands it separates: `x - 10 - 1` is `(x - 10) - 1`, `x * 2 / 4 * 3` is `((x * 2) / 4) * 3`, and
VBSyntax `(x + 1) * (x - 1) / 2` divides by 2 instead of multiplying by 2. Previously such chains were grouped from
the right (`x - (10 - 1)`), so expressions written like this computed different values; review stored formulas whose
results were adjusted to the former behavior. Two-operand expressions, parenthesized expressions and `^` / `**`
(still right-associative) are unchanged. VBSyntax no longer negates an identifier or literal whose name starts with
`Not` (for example `Nothing`). No signature changed.

<a id="omy-utils-expressions-vbsyntax-numeric-promotion"></a>
## Utils.Expressions.VBSyntax: symmetric numeric promotion and real division

Mixed numeric operands are promoted to the type of higher rank in `Byte < Int16 < Int32 < Int64 < Single < Double`,
whichever side they are on, for `+`, `-`, `*`, `Mod` and comparisons; `/` always produces a `Double`. Expressions such
as `10 - x` (`x` a `Double`), `3 / 4` or `7 * 5 / 2 * 3` now compute `7.5`, `0.75` and `52.5` instead of `8`, `0` and
`51`, and their compiled types change accordingly (`Double` instead of `Int32`). A typed delegate such as `Func<int>`
still compiles (the body is converted to the return type), but the `Double` result is truncated once at the end
instead of after each integer division (`7 * 5 / 2 * 3` gives `52` instead of `51`). Mixed-type comparisons that used
to throw now compile, and `2 = 2.5` with constant operands is `False`. Mixing `SByte`, `UInt16`, `UInt32`, `UInt64` or
`Decimal` with another numeric type now throws `NotSupportedException`: convert one operand explicitly to the type
you want (operations between two operands of the same such type are unchanged). A nullable operand on either side
now keeps the result nullable. Arithmetic between two `Byte` operands (which used to throw) returns an `Int32`.

<a id="omy-utils-simplifier-options"></a>
## Expression engine: one options object for the simplifier

`ExpressionSimplifierOptions` now also holds `PolynomialFactoring`, `CommonDivisorFactoring` (both off by default),
`SimplifyQuotedExpressions` and `ResourceLimits`, and `new ExpressionSimplifier(options)` accepts it. Results are unchanged unless an
option is set. One source-breaking case: `new ExpressionSimplifier(new() { MaxDepth = 100 })`, where the limits were written without
their type name, now means the options; write `new ExpressionSimplifier(new ExpressionResourceLimits { MaxDepth = 100 })`.
