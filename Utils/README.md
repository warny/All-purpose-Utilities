# omy.Utils (base library)

`omy.Utils` is the foundational package of the omy utility family. It provides cross-cutting helpers across arrays, collections, expressions, strings, ranges, math, randomization, async, transactions, and security — all of which other `omy.Utils.*` packages build upon.

## Install
```bash
dotnet add package omy.Utils
```

## Supported frameworks
- net8.0

## Features
- **Arrays** — `Trim`, `Mid`, `PadLeft/Right`, `StartWith/EndWith`, `Replace`, `ConvertToArrayOf`
- **Collections** — `EnumerableEx` extensions, `LRUCache<K,V>`, `IndexedList<K,V>`, `DoubleIndexedDictionary<T1,T2>`
- **Expressions** — `ExpressionOptimiser` for exact, behavior-preserving algebraic rewrites
- **Mathematics** — `MathEx.Mod`, `Round`, `Deg2Rad`/`Rad2Deg` constants
- **Objects** — `FluentResult<T>` chainable predicates, `ConstrainedValue<T>`, `Enumerators.Enumerate`
- **Randomization** — `Random.RandomString` helpers
- **Range** — `IRange<T>`, `DoubleRanges` with overlap/intersect/contains, `IntRange<T>` integer sets with open bounds
- **Security** — TOTP `Authenticator` (Google Authenticator-compatible)
- **Strings** — `Like` wildcard matching, predicate `Trim`, `AddPrefix`/`AddSuffix`
- **Async** — `AsyncExecutor` with parallel, sequential, and threshold-based dispatch
- **Transactions** — `TransactionExecutor` with commit/rollback on failure

The complete list of the available types and functions is in the
[functionality index](https://github.com/warny/All-purpose-Utilities/blob/master/Utils/Functionality.md).

## Arrays

```csharp
using Utils.Arrays;

int[] data = [0, 1, 2, 0, 0];

// Trim matching values from both ends
int[] trimmed = data.Trim(0);          // [1, 2]
int[] trimStart = data.TrimStart(0);   // [1, 2, 0, 0]
int[] trimEnd = data.TrimEnd(0);       // [0, 1, 2]

// Trim by predicate
int[] positives = data.Trim(v => v == 0); // [1, 2]

// Slicing
int[] slice = data.Mid(1, 3);          // [1, 2, 0]
int[] tail  = data.Mid(-2);            // last 2 elements

// Prefix / suffix checks
bool starts = data.StartWith(0, 1);    // true
bool ends   = data.EndWith(0, 0);      // true

// Padding
int[] padded = new int[] { 1, 2 }.PadLeft(5, 0);   // [0, 0, 0, 1, 2]
int[] padded2 = new int[] { 1, 2 }.PadRight(5, 0); // [1, 2, 0, 0, 0]

// Subsequence replacement
byte[] bytes = [1, 2, 3, 2, 1];
byte[] result = bytes.Replace([2, 3], [9]);  // [1, 9, 2, 1]

// Parse strings into typed arrays
int[] parsed = new[] { "1", "2", "3" }.ConvertToArrayOf<int>(); // [1, 2, 3]
```

## Collections

### EnumerableEx extensions

```csharp
using Utils.Collections;

int[] nums = [1, 2, 2, 3, 3, 3];

// Run-length encoding
foreach (var p in nums.Pack())
    Console.WriteLine($"{p.Value} × {p.Repetition}"); // 1×1, 2×2, 3×3

// Restore the original sequence
int[] restored = nums.Pack().Unpack().ToArray();

// Sliding window
foreach (var win in nums.SlideEnumerateBy(3))
    Console.WriteLine(string.Join(",", win)); // 1,2,2  then 2,2,3  etc.

// Append / prepend
int[] extended = nums.FollowedBy([4, 5]).ToArray();
int[] prepended = nums.PrecededBy([0]).ToArray();

// Slice at indexes
var segments = nums.Slice(2, 4).ToArray(); // [[1,2], [2,3], [3]]

// Flatten nested sequences
int[][] nested = [[1, 2], [3, 4]];
int[] flat = nested.Flatten().ToArray(); // [1, 2, 3, 4]

// Count guards (no full enumeration)
bool many = nums.HasManyElements();           // true (> 1)
bool atLeast = nums.HasAtLeastElements(4);   // true

// Subsequence replacement on IEnumerable
int[] seq = [1, 2, 3, 2, 1];
int[] replaced = seq.Replace([2, 3], [9]).ToArray(); // [1, 9, 2, 1]
```

### LRUCache

```csharp
using Utils.Collections;

var cache = new LRUCache<int, string>(capacity: 3);
cache.Add(1, "one");
cache.Add(2, "two");
cache.Add(3, "three");
_ = cache[1];           // promote key 1 to most-recently-used
cache.Add(4, "four");   // evicts key 2 (least recently used)

Console.WriteLine(cache.ContainsKey(2)); // false
Console.WriteLine(cache.ContainsKey(1)); // true
```

### IndexedList

```csharp
using Utils.Collections;

record Product(int Id, string Name);

var list = new IndexedList<int, Product>(p => p.Id);
list.Add(new Product(1, "Apple"));
list.Add(new Product(2, "Banana"));

Product p = list[1]; // lookup by key — O(1)
```

### DoubleIndexedDictionary

```csharp
using Utils.Collections;

// Bidirectional lookup: code ↔ label
var map = new DoubleIndexedDictionary<int, string>();
map.Left.Add(1, "one");
map.Left.Add(2, "two");

string label = map.Left[1];    // "one"
int code     = map.Right["two"]; // 2
```

## Mathematics

```csharp
using Utils.Mathematics;

// Always-positive modulo (unlike %)
int m = MathEx.Mod(-1, 3); // 2  (C# % gives -1)

// Round to arbitrary base
int rounded = MathEx.Round(17, 5);    // 15
double r2   = MathEx.Round(1234.0, 100.0); // 1200

// Degree ↔ radian constants
double radians = 45.0 * MathEx.Deg2Rad; // ≈ 0.785
double degrees = radians * MathEx.Rad2Deg; // 45.0
```

## Objects

### FluentResult — chainable predicates

```csharp
using Utils.Objects;

string? input = "hello";

bool ok = input
    .IsNotNull()
    .Is(s => s.Length > 0)
    .Result; // true

// Branch on result
string output = input
    .Test(s => s.Length > 3)
    .Then(
        v => v.ToUpper(),   // success path
        v => "(too short)"); // failure path
// → "HELLO"
```

### ConstrainedValue — validated wrapper types

```csharp
using Utils.Objects;

public class PositiveInt : ConstrainedValue<int>
{
    public PositiveInt(int value) : base(value) { }
    protected override void CheckValue(int value)
    {
        if (value <= 0)
            throw new ArgumentOutOfRangeException(nameof(value), "Must be positive.");
    }
}

var n = new PositiveInt(5);
int raw = n; // implicit unwrap → 5
new PositiveInt(-1); // throws ArgumentOutOfRangeException
```

### Enumerators — parse numeric ranges from strings

```csharp
using Utils.Objects;

// "1,3,5-8,12" → yields 1, 3, 5, 6, 7, 8, 12
foreach (int i in Enumerators.Enumerate<int>("1,3,5-8,12"))
    Console.Write($"{i} ");

// Continuous range
foreach (int i in Enumerators.Enumerate<int>(1, 5))
    Console.Write($"{i} "); // 1 2 3 4 5
```

## Strings

```csharp
using Utils.String;

// Wildcard matching (* = any sequence, ? = single char)
"hello world".Like("hello*");        // true
"hello world".Like("h?llo w*");      // true
"hello world".Like("*WORLD", ignoreCase: true); // true

// Predicate-based trim
string s = "  ##hello## ";
string t = s.Trim(c => c == ' ' || c == '#'); // "hello"

// Ensure prefix / suffix (idempotent)
"path/".AddPrefix("/");   // "/path/"
"/path".AddSuffix("/");   // "/path/"
"//path".AddPrefix("/");  // "//path" (already present)
```

## Async

```csharp
using Utils.Async;

IAsyncExecutor executor = new AsyncExecutor();

Func<Task>[] tasks =
[
    async () => { await Task.Delay(100); Console.WriteLine("A"); },
    async () => { await Task.Delay(100); Console.WriteLine("B"); },
    async () => { await Task.Delay(100); Console.WriteLine("C"); },
];

// Run all in parallel
await executor.ExecuteParallelAsync(tasks);

// Run sequentially
await executor.ExecuteSequentialAsync(tasks);

// Parallel only when count >= threshold, otherwise sequential
await executor.ExecuteAsync(tasks, parallelThreshold: 3);
```

## Transactions

```csharp
using Utils.Transactions;

class FileWriteAction : ITransactionalAction
{
    public void Execute()  { /* write temp file */ }
    public void Commit()   { /* rename temp → final */ }
    public void Rollback() { /* delete temp file */ }
}

var executor = new TransactionExecutor();
// If any Execute() throws, all completed actions are rolled back in reverse order
executor.Execute([new FileWriteAction(), new FileWriteAction()]);
```

## Ranges

```csharp
using System.Globalization;
using Utils.Range;

// Parse a range string
var ranges = DoubleRanges.Parse("[0;100]");  // closed [0, 100]
Console.WriteLine(ranges.Contains(50.0));   // true
Console.WriteLine(ranges.Contains(101.0));  // false

// Overlap and intersect
var a = DoubleRanges.Parse("[1;5]");
var b = DoubleRanges.Parse("[3;7]");
// Check per-range overlap via IRange<double> members

// Sets of integers; ∞ (or inf) is an open bound
if (IntRange<int>.TryParse("∞-0, 5 - 10, 42", out var set)) // false when any part of the text is not valid
{
    Console.WriteLine(set.Contains(-3)); // true
    Console.WriteLine((~set).ToString(CultureInfo.InvariantCulture)); // 1-4,11-41,43-∞
}
```

## Randomization

```csharp
using Utils.Randomization;

var rng = Random.Shared;

// Fixed-length random string (alphanumeric + space by default)
string token = rng.RandomString(16);

// Custom alphabet
string hex = rng.RandomString(8, "0123456789ABCDEF");

// Variable-length (between min and max)
string s = rng.RandomString(minLength: 4, maxLength: 12);
```

## Security — TOTP authenticator

```csharp
using System.Text;
using Utils.Security;

byte[] key = Encoding.UTF8.GetBytes("MySecretKey12345");

// Google Authenticator-compatible: HMAC-SHA256, 6 digits, 30-second window
var auth = Authenticator.GoogleAuthenticator(key);

string code = auth.ComputeAuthenticator();        // current 6-digit code
bool valid  = auth.VerifyAuthenticator(1, code);  // ±1 window tolerance

// Custom settings
var custom = new Authenticator("HMACSHA512", key, digits: 8, intervalLength: 60);
```

## Expression optimiser

```csharp
using Utils.Expressions;
using System.Linq.Expressions;

var optimiser = new ExpressionOptimiser();

Expression<Func<int, int>> expr = x => (x * 1 + 0) * (x - 0);
var optimised = (Expression<Func<int, int>>)optimiser.Optimize(expr);
Console.WriteLine(optimised); // x => (x * x)

// Only exact, behavior-preserving identities are applied:
// x + 0, x - 0, x * 1, x / 1 (integral and floating, lifted included; floating zeros keep their sign: x + 0.0 is kept),
// x * 0 → 0 for integral operands that are proven discardable (F(x) * 0 keeps the call),
// -(-x), identity conversions, constant short circuits and conditionals, empty block statements.
// Custom operators, checked and decimal arithmetic, quoted expressions and extension nodes are never rewritten,
// the result always has the source type, and input size, work and stack are bounded by ExpressionResourceLimits.
var trusted = new ExpressionOptimiser(ExpressionResourceLimits.Unlimited); // for trusted, very large trees
```

The rules, their guards and the audit behind them are documented in `docs/expressions/ExpressionOptimiser.md`.

## Tracing expression transformations

The transformation engine (`ExpressionTransformer`, `ExpressionSimplifier` and derived transformers) reports its work to a
tracer injected for a scope: every treatment, the rule applied with its input and output, finalizations, resource refusals
and failures. Nothing is traced, allocated or rendered outside a scope.

```csharp
using System.Linq.Expressions;
using Utils.Expressions;
using Utils.Mathematics.Expressions;

var x = Expression.Parameter(typeof(double), "x");
var collector = new ExpressionTraceCollector(capacity: 10_000);   // bounded, keeps the last events
using (ExpressionTransformTracing.Begin(collector))
{
    new ExpressionSimplifier().Simplify(Expression.Add(Expression.Multiply(x, Expression.Constant(1.0)), Expression.Constant(0.0)));
}

ExpressionTransformEvent[] events = collector.GetEvents();
Console.WriteLine(ExpressionTraceExporter.ToText(events));        // nested treatments, rules with before/after
Console.WriteLine(ExpressionTraceCycleAnalyzer.ToText(ExpressionTraceCycleAnalyzer.Analyze(events)));
```

`collector.DroppedEvents` counts the events the collector discarded beyond its capacity; `ExpressionTraceScope.UndeliveredEvents`
counts the events the engine could not deliver at all (a bounded list holds the events whose delivery waits for the stack to
unwind; the final resource refusal is always delivered). The cycle analyzer searches the given trace for recurrences and
periodic rule sequences: it helps diagnose a non-terminating rule set, it does not prove termination. The cost of the
untraced path is tracked by `tests/ExpressionTracingBench`.

## Expression behavior analysis

`ExpressionBehaviorAnalysis` classifies what evaluating an expression tree may do besides producing its value: read mutable
state, be nondeterministic, have side effects, allocate, or throw (arithmetic, runtime or user-code exceptions). It also
reports the parts it could not analyze and those that rely on a `[Deterministic]` declaration. It never compiles or
evaluates the tree, and the simplifier does not consume it yet.

```csharp
using System.Linq.Expressions;
using Utils.Expressions;

var x = Expression.Parameter(typeof(double), "x");

ExpressionBehavior sine = ExpressionBehaviorAnalysis.Analyze(Expression.Call(typeof(Math).GetMethod("Sin", [typeof(double)])!, x));
// sine.Flags == ReadsMutableState (x is free); IsDeterministic, IsSideEffectFree, !MayThrow

ExpressionBehavior discount = ExpressionBehaviorAnalysis.Analyze(Expression.Call(typeof(Pricing).GetMethod("Discount")!, x));
// IsDeterministic and IsSideEffectFree, ReliesOnDeclarations, MayThrowUserCode

ExpressionBehavior clock = ExpressionBehaviorAnalysis.Analyze(Expression.Property(null, typeof(DateTime), nameof(DateTime.Now)));
// Nondeterministic | ReadsMutableState

public static class Pricing
{
    [Deterministic]                                   // a promise of the author, never verified
    public static double Discount(double price) => price * 0.9;
}
```

Only an explicit list of built-in numeric functions is trusted (`Math`, `MathF`, `double`, `float`, `Half`, `decimal`, the
integer types and `BigInteger`, each function by declaring type and signature); user implementations of the static numeric
interfaces are not. See `docs/expressions/BehaviorAnalysis.md` for the contract and the guarantees.

## Simplifier options

`ExpressionSimplifierOptions` holds every option of a simplifier. It is immutable, and can be written with an initializer or with
chained methods (each returns a copy):

```csharp
var a = new ExpressionSimplifier(new() { PolynomialFactoring = true, CommonDivisorFactoring = true });
var b = new ExpressionSimplifier(new ExpressionSimplifierOptions().PolynomialFactoring().CommonDivisorFactoring()); // same options

// x ** 2 - 5 * x + 6 -> (x - 3) * (x - 2)      6 * x + 9 * y -> 3 * (2 * x + 3 * y)
```

| Option | Default | Effect |
|---|---|---|
| `PolynomialFactoring` | `false` | Factors the sums that are polynomials; the result rounds differently. |
| `CommonDivisorFactoring` | `false` | Factors the common divisor of the coefficients of a linear sum. |
| `SimplifyQuotedExpressions` | `false` | Simplifies the quoted lambdas of query providers. |
| `ResourceLimits` | `null` | The limits of the simplifier (`null`: those of its constructor). |
| `NaNFoldingMode` | `Conservative` | What the `NaN` fold may drop. |
| `TrustPolicy`, `AggressiveSimplification`, `ExceptionPreservation` | conservative | The policy axes below. |

## Simplification policies

Three independent policy axes: trusting `[Deterministic]`
declarations, aggressive simplification (allocation identity and side-effect-free nondeterminism on analyzed code), and the
exception categories to preserve. The defaults are conservative, the options are immutable and set at construction. The
default policy gives exactly the historical results. Under any other policy, the zero and one identities also apply to
operands that are not inert: those that keep the operand's evaluation (`F() * 1 -> F()`), and those that drop it
(`t * 0 -> 0`) when the policy lets that evaluation be discarded. Unknown code and side effects are never dropped.

```csharp
using Utils.Expressions;
using Utils.Mathematics.Expressions;

// (x / i) * 0 with integers: the division may throw DivideByZeroException.
ParameterExpression x = Expression.Parameter(typeof(int), "x"), i = Expression.Parameter(typeof(int), "i");
Expression product = Expression.Multiply(Expression.Divide(x, i), Expression.Constant(0));

new ExpressionSimplifier().Simplify(product);                    // kept: the exception is preserved
new ExpressionSimplifier
{
    Options = new ExpressionSimplifierOptions
    {
        ExceptionPreservation = ExpressionExceptionPreservation.Runtime | ExpressionExceptionPreservation.UserCode,
    },
}.Simplify(product);                                             // 0: arithmetic exceptions are not preserved
```

See `docs/expressions/SimplificationPolicies.md` for the contract of each axis and the rules that consume them.

## Related packages
- `omy.Utils.Data` — data record mappers
- `omy.Utils.IO` — stream utilities and binary serialization
- `omy.Utils.Imaging` — imaging and drawing utilities
- `omy.Utils.Xml` — XPath-driven XML processing
- `omy.Utils.Net` — networking helpers (DNS, ICMP, Wake-on-LAN)


[Versioned API documentation](https://warny.github.io/All-purpose-Utilities/v2.0.0/)
