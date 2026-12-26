# Utils — `IntRange<T>` with an open lower bound (2026-10-23)

Found while implementing NTS-52 (`Utils.NumberToString`, PR #658), which works around it and does not change
`Utils.Range`.

**Fixed on 2026-12-26.**

## Cause

- INTRANGE-01: `IntRange<T>` compared start points with `NullableIntEx.LessOrEqual` and `Less`, where `null` is +∞; for a
  start point `null` is -∞. It now uses `CompareStartpoint` and `CompareEndpoint`. `NullableIntEx` itself is correct and
  unchanged.
- INTRANGE-02: the regular expression of the constructor did not accept a sign.

The same review fixed the union of an interval open on the left with the next one, `Contains` after such an interval, the
intervals to remove that were skipped when they did not split the current one (`1-10` minus `0-2;5` gave `3-10`), and an
endless loop when the largest value of the type was removed from an interval open on the right.

## Items

- [x] **INTRANGE-01 — set difference and complement lose an open lower bound.** With
  `a = NumberToStringConverter.ParseRangeExpression("..5")` (canonical `∞-5`, `a.Contains(-3)` is true) and
  `z = ParseRangeExpression("0..")` (`0-∞`):
  - `(a - z).ToString()` is empty, expected `∞--1`;
  - `(~z).ToString()` is empty, expected `∞--1`, so `(a & ~z)` is empty too.

  `Except` / `Complement` (`Except(FullRange, this)`) are suspected in `SimpleRange.Except` when a bound is `null`.
  The intersection is correct (`(a & ParseRangeExpression("..0")).ToString()` is `∞-0`).
- [x] **INTRANGE-02 — a negative upper bound cannot be written.** `new IntRange<long>("∞--1")` parses as `[1]`: the `-`
  of the bound is read as the interval separator. The `..` syntax of `ParseRangeExpression` translates to the same
  form, so `"..-1"` has the same result.

The tests are in `UtilsTest/Objects/IntRangeTests.cs`; one of them compares every operation with the same operation on
sets of values. `ConnectorRangeChecks.CoversNegative` (intersection with `..0`) stays: it is correct.
