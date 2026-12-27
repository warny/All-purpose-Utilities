# Utils.Parser

A parser framework for .NET that can load and execute a **subset of ANTLR4 `.g4` grammars**
at runtime (without mandatory code generation).

## Install

```bash
dotnet add package omy.Utils.Parser
```

> For compile-time grammar compilation (zero runtime `.g4` parsing), see
> [`omy.Utils.Parser.Generators`](https://github.com/warny/All-purpose-Utilities/blob/master/Utils.Parser.Generators/README.md).

## Supported frameworks

- net8.0

## `.g4` file support status

ANTLR4 `.g4` support is currently **partial**.

ANTLR4 compatibility is intentionally conservative: unsupported constructs fail explicitly through diagnostics instead of being silently ignored.


- ✅ Scenarios covered by the `UtilsTest.Parser` test suite are supported.
- ⚠️ Full ANTLR4 compatibility is not guaranteed for every advanced syntax/rule.
- ✅ If you need stricter build-time guarantees, also use `omy.Utils.Parser.Generators`.

### Known missing or limited features

The items below are not guaranteed yet and should be considered missing or limited support areas:

- Full ANTLR4 parity across all grammar constructs (combined/parser/lexer edge cases).
- Embedded target-language actions and action-dependent behavior parity with ANTLR4 toolchains.
- Complete semantic predicate and advanced precedence behavior parity in all grammar shapes.
- Full interoperability parity for complex multi-file grammar composition/import scenarios.
- Complete error-recovery parity with ANTLR4-generated parsers in highly ambiguous grammars.

If a grammar relies on one of these areas, validate it with targeted tests before production rollout.

### Detailed compatibility reference

Start with the normative [`2.0.0 production support contract`](https://github.com/warny/All-purpose-Utilities/blob/master/docs/parser/ProductionSupportContract.md) to determine what is guaranteed. For a detailed, implementation-aligned inventory (including diagnostics mapping and architectural limits), see [`docs/parser/Antlr4CompatibilityMatrix.md`](https://github.com/warny/All-purpose-Utilities/blob/master/docs/parser/Antlr4CompatibilityMatrix.md); that technical matrix does not expand the product contract.

See the [`2.0.0` API documentation](https://warny.github.io/All-purpose-Utilities/v2.0.0/), or [`latest`](https://warny.github.io/All-purpose-Utilities/latest/) for the current development state.

### `superClass` compatibility contract

`superClass` is treated as compatibility metadata:

- accepted by grammar ingestion,
- preserved in grammar options,
- normalized into `EffectiveGrammarOptions` (`ParserSuperClass` / `LexerSuperClass`),
- exposed through extension metadata (`GrammarExtensionBinding`).

It is not interpreted as automatic runtime inheritance execution for parser or lexer behavior.

## Key concepts

| Class / Type | Role |
|---|---|
| `ParserDefinition` | Immutable description of a grammar (rules, modes, imports, options). |
| `Rule` | A single lexer or parser rule with its content tree and declaration order. |
| `RuleContent` | Abstract base for grammar elements: `LiteralMatch`, `RangeMatch`, `CharSetMatch`, `Sequence`, `Alternation`, `Quantifier`, `RuleRef`, `Negation`, `LexerCommand`, … |
| `LexerEngine` | Tokenizes a character stream using lexer rules (maximal-munch, lexer modes, `skip` / `more` / `pushMode` / `popMode`). |
| `ParserEngine` | Builds a parse tree from a token list using parser rules (backtracking recursive-descent, left-recursion detection, precedence predicates). |
| `ActiveParseState` *(internal)* | Infrastructure record representing an explicit active parser branch/state candidate. Exposes two distinct key projections: `ToStateKey()` (scheduler identity) and `ToBranchEquivalenceKey()` (semantic pruning equivalence). |
| `ActiveParseStateKey` *(internal)* | **Scheduler identity key.** Uniquely identifies a parse state for registry/scheduling purposes. Includes alternative index, priority, and continuation — fields that distinguish every scheduler path but must not be used for ambiguity pruning. |
| `ActiveParseBranchEquivalenceKey` *(internal)* | **Semantic pruning key.** Groups branches that reached the same parser-state shape (rule, origin, end position, cursor kind/index). Excludes alternative index, priority, and label — those are handled by `HasDistinctSemantics`. |
| `ParseTreeNavigator` | Fluent, index- and name-based navigation over a `ParseNode` tree. |
| `ParseTreeCompiler<TContext,TResult>` | Generic depth-first compiler: descent handlers enrich context top-down; ascent handlers fold results bottom-up. |
| `Antlr4GrammarConverter` | Compiles a `.g4` source string into a `ParserDefinition` at runtime. |
| `RuleResolver` | Validates and enriches a `ParserDefinition` (rule-kind inference, reference validation). |

---


### Parser runtime architecture notes

`ParserEngine` keeps the current recursive/backtracking execution model, and introduces
an internal `ActiveParseState` normalization layer for branch candidates.

This layer is now orchestrated by an internal `AlternativeScheduler` that executes alternatives sequentially in deterministic order, applies `ActiveParseBranchEquivalenceKey`-based pruning, and selects the same winning branch as before.

- This is **infrastructural only**: no public API changes.
- Current diagnostics and parse-tree behavior remain unchanged.
- The abstraction is used to prepare future explicit scheduling features (shared
  alternative evaluation, continuation-driven orchestration, pruning strategies),
  without enabling parallel parsing at this stage.
- `ParserEngine` also keeps an internal look-ahead cache keyed by rule name, origin position, alternative index, minimum precedence, and alternation cursor context.
- The cache stores lightweight structured look-ahead probe observations only (immediate reject vs requires parse, plus first token snapshot), does not store parse trees, does not replace `ParserStateRegistry`, and does not change alternative selection semantics.
- The scheduled alternative look-ahead layer now performs conservative first-token probing for simple literal matches and lexer-rule references; unsupported or ambiguous constructs return `Unknown` and fall back to normal parsing.
- The scheduled alternative look-ahead layer can also classify structurally epsilon-capable constructs (for example optional `?`, zero-or-more `*`, or empty sequences) as `EpsilonPossible`. This remains informational only and never bypasses normal parsing execution.
- The scheduled alternative look-ahead layer can also record shallow expected-token observations for simple literals, lexer-rule references, and flat token alternations. These observations remain informational only and are not used for adaptive prediction or alternative ranking.
- The look-ahead layer can now detect shared shallow first-token candidates across alternatives from those expected-token observations. This is metadata only: it does not change scheduling, pruning, alternative selection, diagnostics, or parser output.
- The runtime now includes a structural continuation descriptor model that represents shallow continuation identities and shared-prefix continuation metadata. Continuations are not yet scheduled or executed.
- The runtime now also includes structural shared-prefix execution planning metadata that associates shared-token observations with continuation descriptors. These plans are not executed and do not alter parser behavior.
- During deterministic alternative orchestration, the scheduler now computes those structural shared-prefix plans as informational metadata only; there is still no shared-prefix execution, continuation scheduling/resumption, adaptive prediction, or parallel parsing.
- There is no continuation queue, no continuation execution/resumption, no shared-prefix parsing, no adaptive prediction, and no parallel parsing in this step.
- There is still no shared look-ahead graph, no adaptive prediction, no parallel parsing, no continuation queue, and nested alternations are not structurally explored yet.
- The current implementation only applies negative shortcut reuse to top-level rule alternative scheduling and left-recursive seed scheduling. Nested alternations are intentionally excluded in this step to preserve diagnostic stability and keep the optimization conservative.
- The scheduled alternative cursor context is part of the cache key so observations cannot be reused across different parser-shape positions, such as a rule-root choice and a nested alternation.
- Execution remains sequential: no parallel alternative parsing, no continuation queue, and no shared look-ahead graph in this step.

#### Two separate identity concepts on `ActiveParseState`

`ActiveParseState` deliberately exposes two distinct key projections:

| Method | Returns | Purpose | Fields included |
|---|---|---|---|
| `ToStateKey(precedence)` | `ActiveParseStateKey` | Scheduler identity — uniquely tags every parser path for registry and cycle detection | rule name, origin position, current position, alternative index, alternative priority, cursor index/kind, minimum precedence, continuation |
| `ToBranchEquivalenceKey()` | `ActiveParseBranchEquivalenceKey` | Semantic pruning — groups branches that reached the same parser-state shape | rule name, origin position, end/current position, cursor kind, cursor index |

`ActiveParseBranchEquivalenceKey` intentionally excludes alternative index, priority,
label, and continuation. Two branches that consumed the same input span and left the
cursor at the same shape are shape-equivalent regardless of which alternative produced
them. Whether those branches are also *semantically* equivalent (i.e., safe to prune) is
decided separately by `HasDistinctSemantics`, which checks label, associativity, and the
presence of predicates or actions. Pruning occurs only when both conditions hold: same
shape key **and** `HasDistinctSemantics` returns `false`.


### Runtime observation and export contract

Runtime observation is passive, descriptive, and non-authoritative.

- Observation contract (runtime semantics): `AlternativeRuntimeObservation`, `ParserRuntimeObservationKind`, `ParserRuntimeObservationStatus`, `IParserRuntimeObserver`.
- Export contract (tooling renderers): `RuntimeObservationTextWriter`, `RuntimeObservationJsonWriter`.

These are intentionally separate contracts. Export formats are deterministic tooling outputs, not replay or parser-control mechanisms.

See [`docs/parser/RuntimeObservationAndExportContract.md`](https://github.com/warny/All-purpose-Utilities/blob/master/docs/parser/RuntimeObservationAndExportContract.md) for guarantees, non-guarantees, and stability boundaries.

## Quick start

### 1 — Parse a grammar from a `.g4` string

```csharp
using Utils.Parser.Bootstrap;

var definition = Antlr4GrammarConverter.Parse("""
    grammar Exp;
    eval        : additionExp EOF ;
    additionExp : multiplyExp (('+' | '-') multiplyExp)* ;
    multiplyExp : atomExp (('*' | '/') atomExp)* ;
    atomExp     : Number | '(' additionExp ')' ;
    Number      : [0-9]+ ('.' [0-9]+)? ;
    WS          : [ \t\r\n]+ -> skip ;
    """);
```

### 2 — Tokenize source text

```csharp
using Utils.Parser.Runtime;

var lexer  = new LexerEngine(definition);
var tokens = lexer.Tokenize(new StringReader("1 + 2 * 3")).ToList();

foreach (var token in tokens)
    Console.WriteLine($"{token.RuleName,-12} {token.Text}");
// Number       1
// +
// Number       2
// *
// Number       3
```

### 3 — Build a parse tree

```csharp
var parser = new ParserEngine(definition);
var tree   = parser.Parse(tokens);

if (tree is ErrorNode err)
    Console.Error.WriteLine(err.Message);
```

### 4 — Navigate the parse tree

`ParseTreeNavigator` wraps any `ParseNode` and provides fluent navigation:

```csharp
var nav = new ParseTreeNavigator(tree);

// Index-based
var firstChild = nav[0];

// Name-based (first direct child with that rule name)
var addition = nav.Child("additionExp");

// Recursive descent to first matching descendant
var number = nav.Descendant("Number");

// Access the underlying token of a leaf node
string text = nav[0].Token?.Text ?? "";

// Enumerate children
foreach (var child in nav.Children())
    Console.WriteLine(child.RuleName);
```

### 5 — Compile a parse tree with `ParseTreeCompiler<TContext, TResult>`

`ParseTreeCompiler<TContext, TResult>` traverses the tree in two ordered phases per node:

1. **Descent** (top-down) — enrich the context before children are visited (push a scope, resolve a type, …)
2. **Ascent** (bottom-up) — fold child results into a value for the current node

Handlers are registered either **by rule name** (exact match, O(1)) or **by predicate**
(`Func<ParseTreeNavigator, bool>`, checked in registration order). Rule-name handlers
are resolved first; predicate handlers are tried only when no name-based handler matches.
`Default*` fallbacks are consulted last.

```csharp
var compiler = new ParseTreeCompiler<object?, double>()
    .OnAscend("Number",      (nav, _)       => double.Parse(nav.Token!.Text))
    .OnAscend("atomExp",     (nav, _, kids) => kids[0] ?? 0)
    .OnAscend("multiplyExp", (nav, _, kids) =>
    {
        double result = (double)kids[0]!;
        for (int i = 1; i + 1 < kids.Count; i += 2)
        {
            var op  = nav[i].Token!.Text;
            var rhs = (double)kids[i + 1]!;
            result  = op == "*" ? result * rhs : result / rhs;
        }
        return result;
    })
    .OnAscend("additionExp", (nav, _, kids) =>
    {
        double result = (double)kids[0]!;
        for (int i = 1; i + 1 < kids.Count; i += 2)
        {
            var op  = nav[i].Token!.Text;
            var rhs = (double)kids[i + 1]!;
            result  = op == "+" ? result + rhs : result - rhs;
        }
        return result;
    })
    .OnAscend("eval", (nav, _, kids) => kids[0]);

double value = compiler.Compile(tree, null) ?? 0;
Console.WriteLine(value); // 7
```

#### Predicate-based handlers

Use a predicate when the same logic applies to several rules that share a structural
property rather than a common name:

```csharp
// Collect the text of every leaf token, regardless of its rule name.
var tokens = new List<string>();

var compiler = new ParseTreeCompiler<int, string>()
    // Fires for any LexerNode (leaf).
    .OnAscend(nav => nav.IsLexer,  (nav, _) =>
    {
        tokens.Add(nav.Token!.Text);
        return nav.Token.Text;
    })
    // Fires for any ParserNode (inner node) — sum child texts.
    .OnAscend(nav => nav.IsParser, (nav, _, kids) =>
        string.Join(" ", kids.Where(k => k is not null)));

compiler.Compile(tree, 0);
```

The descent counterpart adjusts the context for all matching nodes:

```csharp
var compiler = new ParseTreeCompiler<int, int>()
    // Increment depth for every parser (inner) node.
    .OnDescend(nav => nav.IsParser, (nav, depth) => depth + 1)
    .OnAscend("Number", (nav, depth) =>
    {
        Console.WriteLine($"Number at depth {depth}");
        return depth;
    })
    .DefaultAscend((_, _, __) => 0);
```

#### Handler resolution order

| Priority | Registration method | Match condition |
|---|---|---|
| 1 (highest) | `OnDescend(string, …)` / `OnAscend(string, …)` | Rule name equals the registered name |
| 2 | `OnDescend(Func<…,bool>, …)` / `OnAscend(Func<…,bool>, …)` | First predicate in registration order that returns `true` |
| 3 (lowest) | `DefaultDescend` / `DefaultAscend` | Always (fallback) |

### 6 — Resource limits for untrusted input

Every tokenization, parse and parse-tree compilation runs under `ParserResourceLimits.Default` plus an execution-stack
guard. Hostile input (deep nesting, huge or highly ambiguous input) ends with a `ParserResourceLimitException` instead of
a stack overflow or unbounded work; it is a refusal, not a syntax error, and inputs within the limits parse unchanged.

```csharp
using Utils.Parser.Bootstrap;
using Utils.Parser.Runtime;

var definition = Antlr4GrammarConverter.Parse(grammarText);
var strict = new CompiledGrammar(definition, ParserRuntimeFeaturePolicy.Default,
    ParserResourceLimits.Default with { MaxInputCharacters = 10_000, MaxParseDepth = 500 });

try
{
    ParseNode tree = strict.Parse(untrustedText);   // ErrorNode on syntax errors
}
catch (ParserResourceLimitException refusal)
{
    Console.WriteLine($"{refusal.Phase}/{refusal.Kind}: {refusal.Observed} > {refusal.Limit} at {refusal.Offset}");
}
```

Use `ParserResourceLimits.Unlimited` only for trusted input; the stack guard stays active. Defaults and measurements:
[`docs/parser/ParserResourceSafety.md`](https://github.com/warny/All-purpose-Utilities/blob/master/docs/parser/ParserResourceSafety.md).

### 7 — Directories allowed for imported grammars

`Antlr4GrammarProjectCompiler.ParseFromFile` and `CompileFromFile` read the grammars named by `import` and `tokenVocab`.
They only read files of the directory of the entry grammar, of the directory of the program, and of their
subdirectories: a path outside them, such as `tokenVocab='../../secret'`, is reported as not found (`UP0010`).

Give a resolver to choose the directories:

```csharp
using Utils.Parser.ProjectCompilation;

// Only the grammar directory and the shared one; an empty list only allows the grammar directory.
var resolver = new FileSystemGrammarSourceResolver(grammarDirectory, [sharedGrammarDirectory]);

// Any file that the process can read: only for trusted grammars.
var unrestricted = FileSystemGrammarSourceResolver.CreateUnrestricted(grammarDirectory);

var definition = Antlr4GrammarProjectCompiler.Parse("Main", resolver);
```

A symbolic link placed inside an allowed directory is followed.

---


## Runtime observation consumers (tooling)

Runtime observations are passive and non-authoritative. They describe scheduler events and must not drive parser execution.

Example consumer usage:

```csharp
using Utils.Parser.Bootstrap;
using Utils.Parser.Runtime;

var definition = Antlr4GrammarConverter.Parse("""
    grammar Sample;
    start : A ;
    A     : 'a' ;
    WS    : (' ' | '\t' | '\r' | '\n')+ -> skip ;
    """);

var recorder = new RuntimeObservationRecorder();
var policy = ParserRuntimeFeaturePolicy.Default with
{
    RuntimeObserver = recorder
};
var parser = new ParserEngine(definition, policy);
var tokens = new CompiledGrammar(definition).Tokenize("a");

var result = parser.Parse(tokens);
var textTrace = RuntimeObservationTextWriter.Write(recorder.Observations);
var jsonTrace = RuntimeObservationJsonWriter.Write(recorder.Observations);
```

Current observation exports are intentionally limited to the observation payload itself. They do not expose scheduler internals, active parser state internals, replay capabilities, or execution control hooks.


### Runtime trace tooling workflow (illustrative)

The current tooling flow is intentionally one-way and descriptive:

1. Parse with a `RuntimeObservationRecorder` attached to `ParserRuntimeFeaturePolicy`.
2. Export recorder observations with `RuntimeObservationTextWriter` / `RuntimeObservationJsonWriter`.
3. Analyze deterministic observation sequences via `RuntimeTraceAnalyzer.Summarize(...)` and `RuntimeTraceAnalyzer.Compare(...)`.

```csharp
var recorder = new RuntimeObservationRecorder();
var policy = ParserRuntimeFeaturePolicy.Default with
{
    RuntimeObserver = recorder
};

var parser = new ParserEngine(definition, policy);
var result = parser.Parse(tokens);

var textExport = RuntimeObservationTextWriter.Write(recorder.Observations);
var jsonExport = RuntimeObservationJsonWriter.Write(recorder.Observations);

var summary = RuntimeTraceAnalyzer.Summarize(recorder.Observations);
```

For full end-to-end examples and boundary guidance, see
[`docs/parser/RuntimeTraceAnalysis.md`](https://github.com/warny/All-purpose-Utilities/blob/master/docs/parser/RuntimeTraceAnalysis.md).

## Build a grammar programmatically

Every grammar can also be constructed in pure C# using the model objects:

```csharp
using Utils.Parser.Model;
using static Utils.Parser.Model.RuleContentFactory;

var number = new Rule("Number", 0, isFragment: false,
    Alts(Alt(0, Seq(Plus(Range('0','9')), Opt(Seq(Lit("."), Plus(Range('0','9'))))))));

var ws = new Rule("WS", 1, isFragment: false,
    Alts(Alt(0, Seq(Plus(CharSet(" \t\r\n")),
                    new LexerCommand(LexerCommandType.Skip, null)))));

var definition = new ParserDefinition(
    Name: "Calc",
    Type: GrammarType.Combined,
    Options:     [],
    Actions:     [],
    Imports:     [],
    Modes:       [new LexerMode("DEFAULT_MODE", [number, ws])],
    ParserRules: [],
    RootRule:    null);
```

The ANTLR4 meta-grammar itself (`Antlr4Grammar.cs`) is hand-coded this way and serves as
a comprehensive real-world example.

---

## Lexer features

| Feature | Description |
|---|---|
| Maximal munch | The longest-matching rule wins; ties broken by declaration order. |
| Lexer modes | `pushMode`, `popMode`, and `mode` commands switch between named mode stacks. |
| `skip` | Matched text is consumed but no token is emitted. |
| `more` | Matched text is accumulated and prepended to the next emitted token. |
| Panic mode | An unrecognized character emits an `ERROR` token and advances by one character. |
| Fragment rules | Rules marked `fragment` are never emitted; they exist only as reusable building blocks. |

## Parser features

| Feature | Description |
|---|---|
| Backtracking | Each alternative is tried in priority order; the cursor is restored on failure. |
| Explicit alternative scheduling | Alternatives are evaluated sequentially in deterministic order; equivalent branches may be pruned, and the best match (longest, then lowest priority) is selected. |
| Left-recursion handling | Direct left-recursive rules are detected at resolution time and parsed using a seed-and-extend loop. |
| Precedence predicates | `<assoc=right>` / priority-annotated alternatives are respected during left-recursive extension. |
| Trailing-token validation | `Parse()` returns an `ErrorNode` when unconsumed tokens remain after the root rule. |
| Registry-backed invocation reuse | Completed rule invocations are centralized in `ParserStateRegistry` and reused only for matching `(rule, position, precedence)` identities. |
| Continuation tracking (preparatory) | Shared rule invocations register continuation metadata in `ParserStateRegistry` to prepare future active-state scheduling work. |
| Non-progressive quantifier guard | Quantifier iterations (`*`, `+`) that match without consuming any token are stopped immediately (`PARSER002`). |
| Non-progressive left-recursion guard | Left-recursive extensions that produce no token progress are stopped and reported (`PARSER003`). |
| Parser state cycle detection | Repeated parser states (same rule, position, and alternative index) during alternative exploration are detected and skipped (`PARSER001`). |
| Ambiguous alternative pruning | Structurally equivalent branches are pruned; the lower-priority winner is kept (`UP1013`). |

### Registry-backed reuse semantics

`ParserStateRegistry` is currently authoritative for completed invocation reuse:

- Reuse key: `(ruleName, originPosition, minimumPrecedence)`.
- Reusable completion can be:
  - a successful parse result (`ParseNode`),
  - or a deterministic failure for the same invocation key.
- When both success and failure entries exist for a key, success is preferred.
- Failure reuse avoids re-evaluating the same failing rule invocation across backtracked alternatives.

Current scope is intentionally limited:

- ✅ implemented: completed invocation reuse + continuation metadata recording.
- ❌ not implemented yet: shared look-ahead, continuation-driven parsing, or concurrent alternative execution.

## Grammar validation

`RuleResolver` enforces grammar type constraints before resolution:

- **Lexer grammars** (`lexer grammar`) must not contain parser rules — violators raise `GrammarValidationException` with diagnostic `UP0008`.
- **Parser grammars** (`parser grammar`) must not declare their own lexer rules — violators raise `GrammarValidationException` with diagnostic `UP0007`. Merged definitions (after project-level imports are resolved) are exempt from this check since imported lexer rules are expected.

`Antlr4GrammarProjectCompiler` performs an additional pre-merge validation step (`ValidateEntryGrammarTypeConstraints`) that catches lexer rules declared directly inside the entry parser grammar before any merging takes place.

---

## Diagnostics

The runtime parser and the source generator now share the same diagnostic model
(`Utils.Parser.Diagnostics`), including descriptor codes and message templates.

### Code scheme

| Prefix | Severity | Purpose |
|---|---|---|
| `UP0xxx` | Error | Blocking errors (unresolved rules, grammar type violations, import failures, …) |
| `UP1xxx` | Warning | Unsupported / ignored / partial behavior (embedded actions, left-recursion handling, registry reuse traces, …) |
| `UP5xxx` | Warning | Best-effort recovery warnings (trailing tokens, ambiguous constructs, …) |
| `UP8xxx` | Info | Informational runtime events |
| `UP9xxx` | Debug | Detailed execution traces (entering/leaving rules, backtracking, registry reuse hits, …) |
| `PARSER0xx` | Warning / Info | Runtime safety guard events (cycle detection, non-progressive loop termination) |

Severity is derived from the code prefix (not manually assigned per call site).

### Shared descriptor table

Use `ParserDiagnostics` to access named descriptors and global lookup:

```csharp
var descriptor = ParserDiagnostics.UnexpectedToken;
var allByCode = ParserDiagnostics.All;
```

### Collecting diagnostics at runtime

```csharp
using Utils.Parser.Diagnostics;

var diagnostics = new DiagnosticBag();
var definition = Antlr4GrammarConverter.Parse(grammarText, diagnostics);
```

`DiagnosticBag` supports direct `Add(...)`, descriptor-based `Add(...)`, range merge,
read-only enumeration, and severity filtering (`GetAtLeast(...)`).

### Generator compatibility

`Utils.Parser.Generators` uses the same `ParserDiagnostics` descriptors and `DiagnosticBag`
during `.g4` parsing, then maps emitted diagnostics to Roslyn diagnostics.

---

## Self-describing design

The ANTLR4 grammar reader is itself built with the same `ParserDefinition`, `Rule`, and
`RuleContent` objects that every other grammar uses. There is no special-cased code for the
meta-grammar — it is a first-class consumer of the framework.

---

## Current limitations

The parser framework targets broad ANTLR4 compatibility, but some constructs are currently
parsed in a simplified way, stored without full semantics, or ignored by one pipeline.
The points below reflect the current implementation behavior.

### ANTLR4 G4 feature support matrix

| ANTLR4 feature | Runtime converter + engine (`Antlr4GrammarConverter` / `LexerEngine` / `ParserEngine`) | Source generator parser (`G4Parser`) | Notes |
| --- | --- | --- | --- |
| Grammar options (`options { ... }`) | ✅ Supported (ingested) | ⚠️ Partially supported | Runtime keeps effective options. |
| Grammar imports (`import ...`) | ⚠️ Partially supported | ❌ Not supported | Runtime parses imports with resolver constraints. |
| `tokens { ... }` block | ⚠️ Parsed but not mapped | ❌ Not supported | Recognized but ignored in model conversion. |
| `channels { ... }` block | ⚠️ Parsed but not mapped | ❌ Not supported | Recognized but ignored in model conversion. |
| Top-level grammar actions (`@... { ... }`) | ⚠️ Parsed but not executed | ❌ Not supported | Stored metadata only. |
| Rule actions (`@init`, `@after`, inline `{...}`) | ⚠️ Partially supported | ⚠️ Parsed as raw blocks | Runtime exposes an action executor abstraction; default policy stores actions and does not execute them. |
| Semantic predicates (`{...}?`) | ⚠️ Parsed but not enforced | ⚠️ Parsed as raw blocks | Runtime accepts as empty successful matches. |
| `returns [...]` | ⚠️ Partially supported | ❌ Not supported | Runtime stores raw return text. |
| `locals`, `throws`, `catch`, `finally` | ⚠️ Parsed but ignored | ❌ Not supported | No runtime semantics yet. |
| Rule labels | ⚠️ Partially supported | ⚠️ Partially supported | Runtime applies labels on `RuleRef` paths. |
| Lexer commands (`skip`, `more`, `channel`, `type`, `pushMode`, `popMode`, `mode`) | ✅ Supported | ⚠️ Parsed without full validation | Runtime validates command names and known behaviors. |
| Unknown lexer commands | ❌ Not supported (explicit error) | ⚠️ Kept as parsed tokens | Runtime rejects unknown commands. |
| Direct left recursion | ⚠️ Partially supported | N/A | Runtime supports guarded direct left recursion. |
| Indirect left recursion | ❌ Not supported | ❌ Not supported | Explicitly diagnosed as unsupported. |
| Precedence predicates (`precpred(_ctx, N)`) | ⚠️ Partially supported | ❌ Not supported | Runtime extraction is pattern-based. |
| Error recovery during parsing | ❌ Not supported | ⚠️ Best-effort parser behavior | Runtime returns `ErrorNode` on failure. |

### Grammar ingestion (runtime converter: `Antlr4GrammarConverter`)

- `options { ... }`, `import ...`, and top-level `@... { ... }` actions are ingested.
- `tokens { ... }` and `channels { ... }` are recognized by the meta-grammar but not mapped
  into `ParserDefinition` during conversion.
- `returns [...]` is currently stored as one raw argument-block string (`RuleReturn(raw, raw)`),
  not as structured typed returns.
- `throws`, `locals`, `catch`, `finally`, rule arguments, and rule modifiers are parsed by the
  meta-grammar but not converted into dedicated runtime semantics.
- Only `@init` and `@after` rule actions are mapped to dedicated rule-level action slots.
- Labels on `labeledElement` are applied when the labeled item is a `RuleRef`; labels on
  non-reference items are currently ignored.

### Runtime semantics (`LexerEngine` / `ParserEngine`)

- Embedded actions and semantic predicates are parsed and stored. Embedded actions are routed through a policy abstraction and default to not executed; semantic predicates are evaluator-driven.
- Precedence is only enforced through recognized `precpred(_ctx, N)` patterns.
- `precpred` extraction is regex-based; if the level cannot be parsed, precedence falls back
  to `0`.
- Lexer commands are restricted to known commands (`skip`, `more`, `channel`, `type`,
  `pushMode`, `popMode`, `mode`); unknown command names raise a conversion error.
- Parsing is not error-recovering: parsing failures return `ErrorNode`, and trailing tokens are
  reported as an error instead of attempting recovery.
- Runtime safety guards stop non-progressive loops in quantifiers (`*`, `+`, `?`) and
  repeated parser-state cycles during branch exploration.
- Direct left-recursive extension is guarded by strict input-progress checks to avoid
  non-terminating expansion attempts.
- Backtracking is still part of the current architecture and has not been removed yet.
- Runtime safety guards (`PARSER001`–`PARSER003`) stop non-terminating patterns:
  `PARSER001` aborts repeated parser states; `PARSER002` stops zero-progress quantifier iterations;
  `PARSER003` stops zero-progress left-recursive extension loops.

### Source generator pipeline limitations (`G4Parser`)

- The generator parser is best-effort by design: `Expect(...)` methods do not fail hard and may
  silently continue on missing tokens.
- `tokens { ... }`, `channels { ... }`, `import ...`, and `@...` actions are skipped.
- Rule headers are simplified: text before `:` (such as `returns`, `throws`, `locals`, and other
  pre-`:` constructs) is skipped rather than modeled.
- Embedded actions/predicates are represented as raw block text (`G4EmbeddedAction`) without
  semantic execution in the generator parser itself.
- Lexer command arguments are currently parsed only from parenthesized identifiers.

### Runtime vs source generator differences

- Runtime conversion keeps a subset of prequel metadata (`options`, `imports`, grammar actions),
  while the source generator skips imports and grammar actions entirely.
- Runtime conversion throws explicit errors for unknown lexer commands; the source generator keeps
  lexer commands as parsed name/argument pairs without command-name validation at parse time.
- Both pipelines recognize large parts of ANTLR4 syntax, but they do not currently provide full
  ANTLR4 semantic equivalence for actions, predicates, exception handlers, and advanced rule
  header metadata.

---

## License

Apache 2.0 — see the repository root for details.


## Runtime policy defaults and safety boundaries

`ParserEngine` routes semantic predicates and embedded parser actions through `ParserRuntimeFeaturePolicy`.
By default, behavior remains conservative:

- predicates -> `NotEvaluated`;
- actions -> `NotExecuted`.

Custom `ISemanticPredicateEvaluator` and `IParserActionExecutor` implementations may influence branch acceptance and may execute action logic.
Memoization currently reuses rule results by `(rule, input position, precedence)` and does not model external semantic/action state, so custom runtime policies should remain deterministic for equivalent invocations.

`ParserRuntimeFeaturePolicy.ExecutionStateManager` and `ParserRuntimeFeaturePolicy.RuleInvocationFrameManager` are required. Prefer deriving policies from `ParserRuntimeFeaturePolicy.Default` so the no-op `NullParserExecutionStateManager.Instance` and `NullParserRuleInvocationFrameManager.Instance` are preserved automatically:

```csharp
var policy = ParserRuntimeFeaturePolicy.Default with
{
    SemanticPredicateEvaluator = customEvaluator
};
```

Direct policy construction must provide both managers explicitly to keep conservative behavior:

```csharp
var policy = new ParserRuntimeFeaturePolicy
{
    SemanticPredicateEvaluator = new DefaultSemanticPredicateEvaluator(),
    ParserActionExecutor = new DefaultParserActionExecutor(),
    ExecutionStateManager = NullParserExecutionStateManager.Instance,
    RuleInvocationFrameManager = NullParserRuleInvocationFrameManager.Instance
};
```

The invocation-frame manager is passive infrastructure for future rule metadata execution; it does not bind typed rule parameters, returns, locals, throws/catch/finally metadata, or rule options. The execution-state manager is used for managed parser attempt-boundary rollback, but action buffering remains unsupported.

Current runtime still does not provide ANTLR-compatible typed rule invocation semantics, rollback-safe external mutable semantic state, speculative action replay, continuation replay, or shared-prefix execution.

## Grammar project composition

`Antlr4GrammarProjectCompiler` now obtains all graph, visibility, and rule-selection decisions from one deterministic, Roslyn-free composition plan. Grammar identities combine the ordinal declared name and logical source path; rule identities additionally retain parser/lexer domain and lexer mode. Dependencies preserve declaration order and distinguish full imports from `tokenVocab` edges.

Entry declarations mask imported declarations. Distinct imported declarations with the same unqualified rule name are recorded as a collision, while the first declaration in deterministic source-order depth-first traversal remains effective for backward compatibility; diamonds to the same structural declaration are deduplicated. Cycles, missing dependencies, ambiguous sources, aliases, paths, masked declarations, and provenance remain explicit in the plan. Aliased imports participate in the current unqualified runtime composition for backward compatibility, but `Alias.rule` calls are not supported.

`tokenVocab` contributes lexer rules and modes only unless the same grammar is also reached by a full import. Every graph edge preserves both its originally declared dependency kind and the effective kind after lexer-only visibility propagation, including transitive full imports below a `tokenVocab` edge. The plan records separate deterministic lexer-only and full paths, so each effective rule's provenance actually establishes its reported visibility; rules reachable through both paths use the first full path. The entry grammar alone owns the root, options (including `language`, `superClass`, `caseInsensitive`, and custom options), and grammar actions. Imported options/actions are retained only through source provenance and are not silently merged. `ParserDefinition.Imports` remains descriptive; execution requires the effective merged definition returned by the project compiler.

## `2.0.0` package train

Direct consumers normally reference `omy.Utils.Parser`; generator users additionally reference `omy.Utils.Parser.Generators` as an analyzer, and expression-policy users reference `omy.Utils.Parser.Expressions`. `omy.Utils.Parser.Source`, `omy.Utils.Parser.Diagnostics`, and `omy.Utils.Parser.Antlr4.Common` are primarily shared infrastructure dependencies. All seven packages use the synchronized `2.0.0` product-train version. Runtime dependencies are expressed as NuGet dependencies, while generator support assemblies are embedded beside the Roslyn analyzer. Candidate archives are selected by `eng/product-train-manifest.json` and validated through an isolated local feed before publication. Publishing the train cannot be transactional and must follow dependency order.

[Versioned API documentation](https://warny.github.io/All-purpose-Utilities/v2.0.0/)

### Packaged composition acceptance

The package train is exercised without project references through `Antlr4GrammarProjectCompiler` and the generated facade. Acceptance covers direct/transitive imports, separate lexer/parser grammars, `tokenVocab`, populated and empty modes, local masking, root ownership, collisions, missing/cyclic/ambiguous dependency diagnostics, and real incremental rebuilds after imported grammar, import-edge, vocabulary, and collision changes.
