# Stability campaign (mission C3d.1)

Cases: 71180, at most 8 passes, strict structural comparison (no hash).

| Category | Cases |
|---|---:|
| error@1 | 2 |
| fixed@0 | 2576 |
| fixed@1 | 68563 |
| fixed@2 | 36 |
| fixed@3 | 2 |
| fixed@4 | 1 |

First rule of the second pass that changes its input (cases not stable after one pass):

| Rule | Cases |
|---|---:|
| DivideWithZeroOrOne | 19 |
| AdditionOfEqualsElements | 18 |
| FlattenAdditiveChain | 2 |

Families (rule :: residue of the first pass => second pass, leaves abstracted), with a reduced example:

| Family | Cases | Cycles | Example |
|---|---:|---:|---|
| `DivideWithZeroOrOne :: ((∞ * a) / 1) => (∞ * a)` | 13 | 0 | `(1 / 0) / (-1 / x)` |
| `AdditionOfEqualsElements :: (a + (a * (b + c))) => (a * (1 + (b + c)))` | 8 | 0 | `(2 + (2 * (y * (x1 + x2)))) + (2 * y)` |
| `DivideWithZeroOrOne :: ((-∞ * a) / 1) => (-∞ * a)` | 6 | 0 | `(-1 / 0) / (-1 / x)` |
| `AdditionOfEqualsElements :: (a + (a * (1 + b))) => (a * (2 + b))` | 5 | 0 | `(2 + (2 * (y * (1 + x6)))) + (2 * y)` |
| `AdditionOfEqualsElements :: ((1 / a) + (1 / a)) => (2 / a)` | 3 | 0 | `(x ** -1) + (x ** -1)` |
| `FlattenAdditiveChain :: ((2 * a) + (2 * b)) => (2 * (a + b))` | 1 | 0 | `(2 * (y * ((x1 + x2) + x3))) + (2 * (y * (x1 + x2)))` |
| `AdditionOfEqualsElements :: (a + (a * (b * (1 + c)))) => (a * (1 + (b * (1 + c))))` | 1 | 0 | `(2 * (f1 * (f3 * (f4 * (f5 * (f6 * (f8 * (1 + x0)))))))) + (2 * (f1 * (f3 * (f4 * (f5 * f6)))))` |
| `AdditionOfEqualsElements :: ((a * (b + (c + (… + …)))) + (a * (d + (e + (… + …))))) => (a * (b + (c + (d + (… + …)))))` | 1 | 0 | `(2 * (y * (((((((x0 + x1) + x2) + x3) + x4) + x5) + x6) + x7))) + (2 * (y * (((((((y1 + y2) + y3) + y4) + y5) + y6) + y7) + y8)))` |
| `FlattenAdditiveChain :: ((0 - a) + (b * a)) => (a * (-1 + b))` | 1 | 0 | `(x * z) + ((x * z) + (2 * (-1 - z)))` |
