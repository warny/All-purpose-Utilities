# Stability campaign (mission C3d.1)

Cases: 71180, at most 8 passes, strict structural comparison (no hash).

| Category | Cases |
|---|---:|
| error@1 | 2 |
| fixed@0 | 2576 |
| fixed@1 | 68555 |
| fixed@2 | 37 |
| fixed@3 | 9 |
| fixed@4 | 1 |

First rule of the second pass that changes its input (cases not stable after one pass):

| Rule | Cases |
|---|---:|
| DivideWithZeroOrOne | 19 |
| AdditionOfEqualsElements | 13 |
| FlattenMultiplicativeChain | 12 |
| FlattenAdditiveChain | 3 |

Families (rule :: residue of the first pass => second pass, leaves abstracted), with a reduced example:

| Family | Cases | Cycles | Example |
|---|---:|---:|---|
| `DivideWithZeroOrOne :: ((∞ * a) / 1) => (∞ * a)` | 13 | 0 | `(1 / 0) / (-1 / x)` |
| `DivideWithZeroOrOne :: ((-∞ * a) / 1) => (-∞ * a)` | 6 | 0 | `(-1 / 0) / (-1 / x)` |
| `FlattenMultiplicativeChain :: ((1 + Sin((2 * a))) + b) => (1 + (a + Sin((2 * b))))` | 5 | 0 | `(2 + (2 * Double.Sin(x0 + x0))) + (2 * y)` |
| `FlattenMultiplicativeChain :: ((a + (b * (1 + c))) + 1) => (1 + (a + (b * (1 + c))))` | 4 | 0 | `((2 * (y1 * (1 + x1))) + (2 * zy1)) + 2` |
| `AdditionOfEqualsElements :: ((1 / a) + (1 / a)) => (2 / a)` | 3 | 0 | `(x ** -1) + (x ** -1)` |
| `FlattenMultiplicativeChain :: ((a + b) + Sin((c + d))) => (a + (b + Sin((c + d))))` | 3 | 0 | `((2 * y) + (2 * y1)) + (2 * Double.Sin(y1 + y2))` |
| `AdditionOfEqualsElements :: (a + (1 + (a * (b + c)))) => (1 + (a * (1 + (b + c))))` | 3 | 0 | `(2 * y) + ((2 * (y * (x1 + x2))) + 2)` |
| `AdditionOfEqualsElements :: ((1 + (a * (1 + b))) + a) => (1 + (a * (2 + b)))` | 3 | 0 | `(2 + (2 * (y * (1 + x6)))) + (2 * y)` |
| `FlattenAdditiveChain :: ((2 * a) + (2 * b)) => (2 * (a + b))` | 1 | 0 | `(2 * (y * ((x1 + x2) + x3))) + (2 * (y * (x1 + x2)))` |
| `AdditionOfEqualsElements :: (a + (1 + (a * (1 + b)))) => (1 + (a * (2 + b)))` | 1 | 0 | `(2 * y) + (2 + (2 * (y * (1 + y7))))` |
| `AdditionOfEqualsElements :: (a + (a * (1 + b))) => (a * (2 + b))` | 1 | 0 | `(2 * (f1 * (f2 * (f3 * (f4 * (f5 * (1 + x0))))))) + (2 * (f1 * (f2 * (f3 * (f4 * f5)))))` |
| `AdditionOfEqualsElements :: (a + (a * (b * (1 + c)))) => (a * (1 + (b * (1 + c))))` | 1 | 0 | `(2 * (f1 * (f3 * (f4 * (f5 * (f6 * (f8 * (1 + x0)))))))) + (2 * (f1 * (f3 * (f4 * (f5 * f6)))))` |
| `AdditionOfEqualsElements :: ((a * (b + (c + (… + …)))) + (a * (d + (e + (… + …))))) => (a * (b + (c + (d + (… + …)))))` | 1 | 0 | `(2 * (y * (((((((x0 + x1) + x2) + x3) + x4) + x5) + x6) + x7))) + (2 * (y * (((((((y1 + y2) + y3) + y4) + y5) + y6) + y7) + y8)))` |
| `FlattenAdditiveChain :: ((-1 + a) + (a ^' 2)) => (-1 + (a * (1 + a)))` | 1 | 0 | `((x - 1) * 1E+300) + ((x ** 2) * 1E+300)` |
| `FlattenAdditiveChain :: ((0 - a) + (b * a)) => (a * (-1 + b))` | 1 | 0 | `(x * z) + ((x * z) + (2 * (-1 - z)))` |
