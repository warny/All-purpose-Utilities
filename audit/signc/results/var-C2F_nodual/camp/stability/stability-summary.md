# Stability campaign (mission C3d.1)

Cases: 70785, at most 8 passes, strict structural comparison (no hash).

| Category | Cases |
|---|---:|
| cycle:period2 | 47 |
| cycle:period3 | 6 |
| error@1 | 2 |
| fixed@0 | 2898 |
| fixed@1 | 67630 |
| fixed@2 | 201 |
| fixed@3 | 1 |

First rule of the second pass that changes its input (cases not stable after one pass):

| Rule | Cases |
|---|---:|
| FlattenAdditiveChain | 105 |
| SubstractionWithZero(BinaryExpression, ConstantExpression, Expression) | 72 |
| DivideWithZeroOrOne | 49 |
| AdditionOfEqualsElements | 13 |
| AdditionOfConstants | 10 |
| MultiplicationOfEqualsElements(BinaryExpression, Expression, Expression) | 4 |
| (finalization) | 1 |
| MultiplicationWithZeroOrOne(BinaryExpression, ConstantExpression, Expression) | 1 |

Families (rule :: residue of the first pass => second pass, leaves abstracted), with a reduced example:

| Family | Cases | Cycles | Example |
|---|---:|---:|---|
| `FlattenAdditiveChain :: (0 - (c * a)) => (c * a)` | 32 | 0 | `(1E+300 * 1E+300) - (x * 1E+300)` |
| `FlattenAdditiveChain :: (0 - (2 * a)) => (c * a)` | 17 | 0 | `(y / 2) - (z - (0.5 - z))` |
| `SubstractionWithZero(BinaryExpression, ConstantExpression, Expression) :: ((0 - (a / b)) + ((0 - (c / b)) + (d / b))) => ((0 - (a / b)) + ((0 - (c / b)) + (d / b)))` | 16 | 16 | `1 - ((x1 / x0) - ((x2 / x0) - (x3 / x0)))` |
| `DivideWithZeroOrOne :: ((∞ * a) / 1) => (∞ * a)` | 15 | 0 | `(1 / 0) / (1 / x)` |
| `FlattenAdditiveChain :: (0 - (c * a)) => (2 * a)` | 14 | 0 | `(y ** y) - ((1E+300 - z) - z)` |
| `DivideWithZeroOrOne :: ((∞ * a) / -1) => -(∞ * a)` | 13 | 0 | `(1 / 0) / (-1 / x)` |
| `SubstractionWithZero(BinaryExpression, ConstantExpression, Expression) :: (0 - (c * (1 Coalesce 1))) => (c * (1 Coalesce 1))` | 10 | 0 | `100 - (3 * (1 ?? 1))` |
| `AdditionOfConstants :: (a * a) => (a ^' 2)` | 9 | 0 | `(x * y) * y` |
| `DivideWithZeroOrOne :: ((-∞ * a) / 1) => (-∞ * a)` | 6 | 0 | `(-1 / 0) / (1 / x)` |
| `DivideWithZeroOrOne :: ((-∞ * a) / -1) => -(-∞ * a)` | 6 | 0 | `(-1 / 0) / (-1 / x)` |
| `SubstractionWithZero(BinaryExpression, ConstantExpression, Expression) :: (0 - (2 * (a / b))) => (c * (a / b))` | 5 | 0 | `x0 - (2 * (x1 / w))` |
| `MultiplicationOfEqualsElements(BinaryExpression, Expression, Expression) :: (2 * (2 ^' a)) => (2 ^' (1 + a))` | 4 | 0 | `(2 ** x) + (2 ** x)` |
| `SubstractionWithZero(BinaryExpression, ConstantExpression, Expression) :: ((0 - (a / b)) + ((0 - (c / d)) + (e / f))) => ((0 - (a / b)) + ((0 - (c / d)) + (e / f)))` | 4 | 4 | `1 - ((x1 / y1) - ((x2 / y2) - (x3 / y3)))` |
| `FlattenAdditiveChain :: ((0 - a) + ((0 - b) + (c + (0 - (… / …))))) => ((0 - a) + ((0 - b) + (c + (0 - (… / …)))))` | 4 | 4 | `((z - x) - y) - (x / z)` |
| `AdditionOfEqualsElements :: ((1 / a) + (1 / a)) => (2 * (1 / a))` | 3 | 0 | `(x ** -1) + (x ** -1)` |
| `AdditionOfEqualsElements :: ((1 / (a ^' 2)) + (1 / (a ^' 2))) => (2 * (1 / (a ^' 2)))` | 3 | 0 | `(x ** -2) + (x ** -2)` |
| `FlattenAdditiveChain :: ((0 - a) + ((0 - b) + (c / c))) => ((0 - a) + ((0 - b) + (c / c)))` | 3 | 3 | `((x / 0.5) - z) - y` |
| `SubstractionWithZero(BinaryExpression, ConstantExpression, Expression) :: (0 - (c * (c + a))) => (c * (c + a))` | 2 | 0 | `0 - ((1E+300 - x) - (1E+300 * (1E+300 - y)))` |
| `SubstractionWithZero(BinaryExpression, ConstantExpression, Expression) :: (0 - (2 * (c + a))) => (c * (c + a))` | 2 | 0 | `z - ((x - 0.5) * 2)` |
| `FlattenAdditiveChain :: ((0 - a) + ((0 - b) + (c ^' a))) => ((0 - a) + ((0 - b) + (c ^' b)))` | 2 | 2 | `(0 - y) - (1E+300 - ((-2 ** y) - z))` |
| `SubstractionWithZero(BinaryExpression, ConstantExpression, Expression) :: (0 - (c * (c / a))) => (c * (c / a))` | 2 | 0 | `x - ((1E+300 / x) * 0.5)` |
| `FlattenAdditiveChain :: ((0 - a) + ((0 - b) + (c ^' b))) => ((0 - a) + ((0 - b) + (c ^' a)))` | 2 | 2 | `((1E+300 ** x) - z) - x` |
| `SubstractionWithZero(BinaryExpression, ConstantExpression, Expression) :: (0 - (c * a)) => (2 * a)` | 2 | 0 | `(1E+300 - (2 / y)) - (-2 * y)` |
| `FlattenAdditiveChain :: ((0 - a) + ((0 - b) + (1 / c))) => ((0 - a) + ((0 - b) + (1 / c)))` | 2 | 2 | `(1 / y) + (-(x + z))` |
| `AdditionOfEqualsElements :: (a + (a * (1 + (0 - b)))) => (a * (2 + (0 - b)))` | 2 | 0 | `(x * y) + ((1 - z) * (x * y))` |
| `FlattenAdditiveChain :: ((0 - a) + ((0 - b) + (a / c))) => ((0 - a) + ((0 - b) + (b / c)))` | 2 | 2 | `(x / z) - (-2 - (-1 - (x + y)))` |
| `SubstractionWithZero(BinaryExpression, ConstantExpression, Expression) :: (0 - (2 * Log(a))) => (c * Log(a))` | 2 | 0 | `x - (Double.Log(x) + Double.Log(x))` |
| `SubstractionWithZero(BinaryExpression, ConstantExpression, Expression) :: (0 - (c * (a + b))) => (c * (a + b))` | 2 | 0 | `y - (10 * (y + z))` |
| `FlattenAdditiveChain :: (0 - (2 * (a ^' 2))) => (c * (a ^' 2))` | 2 | 0 | `((x - y) * y) - ((2 * y) * y)` |
| `FlattenAdditiveChain :: ((0 - a) + ((0 - b) + (b / a))) => ((0 - a) + ((0 - b) + (a / b)))` | 1 | 1 | `(y / z) + ((1 - z) - y)` |
| `FlattenAdditiveChain :: ((0 - a) + ((0 - b) + (c + (0 - (… ^' …))))) => ((0 - a) + ((0 - b) + (c + (0 - (… ^' …)))))` | 1 | 1 | `((x - z) + (y * -1)) - (0.5 ** y)` |
| `SubstractionWithZero(BinaryExpression, ConstantExpression, Expression) :: (0 - (c * (c / a))) => (2 * (c / a))` | 1 | 0 | `y - (-2 * (1E+300 / y))` |
| `SubstractionWithZero(BinaryExpression, ConstantExpression, Expression) :: (0 - (2 * (a ^' 2))) => (c * (a ^' 2))` | 1 | 0 | `1E+300 - (((y ** 2) + (y ** 2)) - ((0.5 / x) / -1))` |
| `SubstractionWithZero(BinaryExpression, ConstantExpression, Expression) :: (0 - (c * (a / a))) => (c * (a / a))` | 1 | 0 | `z - (1E+300 * (x / x))` |
| `FlattenAdditiveChain :: (0 - (2 * (a / 2))) => (c * (a / 2))` | 1 | 0 | `-2 - ((2 * (x / 2)) + x)` |
| `SubstractionWithZero(BinaryExpression, ConstantExpression, Expression) :: (0 - (2 * a)) => (c * a)` | 1 | 0 | `(1E+300 - (x / z)) - (x - (-2 - x))` |
| `AdditionOfEqualsElements :: (a + (a * (c + b))) => (a * (c + b))` | 1 | 0 | `(0.5 * x) - ((0.5 - z) * (0.5 * x))` |
| `SubstractionWithZero(BinaryExpression, ConstantExpression, Expression) :: (0 - (c * (-1 / a))) => (c * (-1 / a))` | 1 | 0 | `(0 - 1) * ((0.5 * (-1 / x)) - y)` |
| `FlattenAdditiveChain :: ((0 - a) + ((0 - b) + (b / 2))) => ((0 - a) + ((0 - b) + (a / 2)))` | 1 | 1 | `(-1 - y) - (x - (x / 2))` |
| `FlattenAdditiveChain :: ((0 - a) + (a * ((0 - a) + b))) => (a * (-1 + ((0 - a) + b)))` | 1 | 0 | `(-2 * x) - ((-2 * (y - x)) * x)` |
| `FlattenAdditiveChain :: (0 - (c * (c + a))) => (2 * (c + a))` | 1 | 0 | `(z - (-2 * (y - 1E+300))) - y` |
| `FlattenAdditiveChain :: ((0 - a) + ((0 - b) + (a / 2))) => ((0 - a) + ((0 - b) + (b / 2)))` | 1 | 1 | `(z / 2) - (z - (0 - y))` |
| `FlattenAdditiveChain :: ((0 - a) + ((0 - b) + (1 / b))) => ((0 - a) + ((0 - b) + (1 / a)))` | 1 | 1 | `(z ** -1) - (y + z)` |
| `AdditionOfEqualsElements :: (a + (a * ((0 - b) + a))) => (a * (1 + ((0 - b) + a)))` | 1 | 0 | `((y - x) * (-2 * y)) + (-2 * y)` |
| `SubstractionWithZero(BinaryExpression, ConstantExpression, Expression) :: (0 - (c * (2 + a))) => (2 * (2 + a))` | 1 | 0 | `0.5 - (-2 * (z - -2))` |
| `SubstractionWithZero(BinaryExpression, ConstantExpression, Expression) :: (0 - (2 * (a + b))) => (c * (a + b))` | 1 | 0 | `x0 - (2 * (x1 + z))` |
| `AdditionOfEqualsElements :: (a + (a * (c + (0 - b)))) => (a * (c + (0 - b)))` | 1 | 0 | `((3 - x) * (x * z)) + (x * z)` |
| `SubstractionWithZero(BinaryExpression, ConstantExpression, Expression) :: (0 - (c * (a ^' a))) => (c * (a ^' a))` | 1 | 0 | `x - (10 * (x ** x))` |
| `AdditionOfEqualsElements :: ((a + b) * ((a / a) + ((a / a) * Sqrt(b)))) => ((1 + Sqrt(a)) * ((b + a) * (b / b)))` | 1 | 0 | `(-1 * ((x / x) * (x + y))) - (Double.Sqrt(y) * ((x / x) * (x + y)))` |
| `FlattenAdditiveChain :: (0 - (c * (a / b))) => (c * (a / b))` | 1 | 0 | `(z - ((y / z) * 3)) - x` |
| `FlattenAdditiveChain :: ((2 + a) + Cos(c)) => (2 + (a + Cos(c)))` | 1 | 0 | `(((x - -2) * -1) * z) - (Double.Cos(0.5) * z)` |
| `SubstractionWithZero(BinaryExpression, ConstantExpression, Expression) :: ((a + (0 - (a / a))) * ((a * Sqrt(-1)) / 1)) => (a * ((a + (0 - (… / …))) * Sqrt(-1)))` | 1 | 0 | `(x - (x / x)) * (Double.Sqrt(-1) / (1 / x))` |
| `AdditionOfConstants :: (a * (a ^' 2)) => (a ^' c)` | 1 | 0 | `(x * x) * (z * x)` |
| `DivideWithZeroOrOne :: ((Log(c) ^' 2) / 1) => (Log(c) ^' 2)` | 1 | 0 | `Double.Log(0.5) / (1 / Double.Log(0.5))` |
| `FlattenAdditiveChain :: ((((a / c) + (0 - Sin(…))) * Sin(a)) / 1) => (((a / c) + (0 - Sin(a))) * Sin(a))` | 1 | 0 | `((y / 0.5) - Double.Sin(y)) / (1 / Double.Sin(y))` |
| `SubstractionWithZero(BinaryExpression, ConstantExpression, Expression) :: (((1 + (0 - Log(…))) * Log(0)) / 1) => ((1 + (0 - Log(0))) * Log(0))` | 1 | 0 | `(1 - Double.Log(0)) / (1 / Double.Log(0))` |
| `SubstractionWithZero(BinaryExpression, ConstantExpression, Expression) :: ((a * (c ^' b)) + (0 - (c ^' b))) => ((-1 + a) * (c ^' b))` | 1 | 0 | `(y * (y * (1E+300 ** x))) - (y * (1E+300 ** x))` |
| `AdditionOfEqualsElements :: ((a * ((0 - b) + a)) + (b * ((0 - b) + a))) => ((a + b) * ((0 - b) + a))` | 1 | 0 | `(x * (0.5 * (x - y))) + (y * (0.5 * (x - y)))` |
| `SubstractionWithZero(BinaryExpression, ConstantExpression, Expression) :: (a * ((a * (1 + b)) + (0 - ((… + …) * (… + …))))) => -(a * (1 + b))` | 1 | 0 | `((-1 * z) * ((-z) - (x * z))) + ((1 - (-1 * z)) * ((-z) - (x * z)))` |
| `FlattenAdditiveChain :: ((0 - a) + ((0 - b) + (c * (a + b)))) => ((0 - a) + ((0 - b) + (c * (b + a))))` | 1 | 1 | `(z * (y + x)) + ((y * -1) - x)` |
| `SubstractionWithZero(BinaryExpression, ConstantExpression, Expression) :: (a + (a * (1 + (0 - Log(…))))) => (a * (2 + (0 - Log(0))))` | 1 | 0 | `(x * z) + ((1 - Double.Log(0)) * (x * z))` |
| `FlattenAdditiveChain :: ((0 - a) + ((0 - b) + (a * (1 + (… - …))))) => ((0 - a) + (0 - (b ^' 2)))` | 1 | 0 | `((1 - z) / (1 / z)) + ((1 - z) - x)` |
| `DivideWithZeroOrOne :: (Cos(1) / 1) => Cos(1)` | 1 | 0 | `1 / (1 / Double.Cos(1))` |
| `DivideWithZeroOrOne :: ((Log(a) ^' 2) / 1) => (Log(a) ^' 2)` | 1 | 0 | `Double.Log(y) / (1 / Double.Log(y))` |
| `FlattenAdditiveChain :: ((0 - a) + ((0 - b) + (c ^' c))) => ((0 - a) + ((0 - b) + (c ^' c)))` | 1 | 1 | `((-1 - x) + (z ** z)) - y` |
| `FlattenAdditiveChain :: ((0 - a) + ((0 - b) + ((a * (… + …)) + (a ^' 2)))) => ((0 - a) + ((0 - b) + ((b * (… + …)) + (b ^' 2))))` | 1 | 1 | `((-2 - y) - x) + ((y * y) + ((1 - y) * y))` |
| `FlattenAdditiveChain :: ((0 - a) + ((0 - b) + (Sin(c) ^' 2))) => ((0 - a) + ((0 - b) + (Sin(c) ^' 2)))` | 1 | 1 | `((Double.Sin(-2) ** 2) - x) - z` |
| `FlattenAdditiveChain :: ((a * ((0 - b) + (a + (… - …)))) / -1) => (a * ((0 - a) + (b + Log(1))))` | 1 | 0 | `y / (-1 / ((y - x) - Double.Log(1)))` |
| `SubstractionWithZero(BinaryExpression, ConstantExpression, Expression) :: (((a + (0 - (… * …))) * Tan(c)) / 1) => ((a + (0 - (b * (… + …)))) * Tan(c))` | 1 | 0 | `(((-0) - ((x * y) - y)) + x) / (1 / Double.Tan(3))` |
| `DivideWithZeroOrOne :: ((Log(-1) ^' 2) / 1) => (Log(-1) ^' 2)` | 1 | 0 | `Double.Log(-1) / (1 / Double.Log(-1))` |
| `SubstractionWithZero(BinaryExpression, ConstantExpression, Expression) :: (0 - (c * ((a ^' a) ^' 2))) => (c * ((a ^' a) ^' 2))` | 1 | 0 | `0.5 - (10 / ((y ** y) ** -2))` |
| `FlattenAdditiveChain :: ((0 - a) + ((0 - b) + (1 / a))) => ((0 - a) + ((0 - b) + (1 / b)))` | 1 | 1 | `((1 / z) - z) - x` |
| `FlattenAdditiveChain :: ((0 - a) + ((0 - b) + Sin(Cos(b)))) => ((0 - a) + ((0 - b) + Sin(Cos(a))))` | 1 | 1 | `((-1 - y) - z) + Double.Sin(Double.Cos(z))` |
| `SubstractionWithZero(BinaryExpression, ConstantExpression, Expression) :: (0 - (2 * (a + (b ^' 2)))) => (c * (a + (b ^' 2)))` | 1 | 0 | `(z - ((z * z) + (z * z))) - (y + y)` |
| `FlattenAdditiveChain :: ((0 - a) + ((0 - b) + (c + (a * (… + …))))) => ((0 - a) + ((0 - b) + (c + (b * (… + …)))))` | 1 | 1 | `(((-z) + y) - (z * (y - x))) - x` |
| `FlattenAdditiveChain :: ((0 - a) + ((0 - b) + (c * (c + b)))) => ((0 - a) + ((0 - b) + (c * (c + a))))` | 1 | 1 | `(-2 - z) - ((0.5 * (0.5 - x)) - (z - (x + z)))` |
| `SubstractionWithZero(BinaryExpression, ConstantExpression, Expression) :: (((1 + (0 - (… * …))) * ((a + b) * Sin(-1))) / 1) => ((1 + (0 - ((… + …) * Sin(…)))) * ((a + b) * Sin(-1)))` | 1 | 0 | `(1 - (Double.Sin(-1) * (z + x))) / (1 / (Double.Sin(-1) * (z + x)))` |
| `(finalization) :: ((-1 + Sqrt(2)) + (a / b)) => (-1 + ((a / b) + Sqrt(2)))` | 1 | 0 | `((Double.Sqrt(2) - 1) * 1E+300) + ((z / y) * 1E+300)` |
| `DivideWithZeroOrOne :: ((Sin(a) ^' 2) / 1) => (Sin(a) ^' 2)` | 1 | 0 | `Double.Sin(z) / (1 / Double.Sin(z))` |
| `MultiplicationWithZeroOrOne(BinaryExpression, ConstantExpression, Expression) :: (-1 * Tan(a)) => -Tan(a)` | 1 | 0 | `-2 * (Double.Tan(x) * (-1 / -2))` |
| `FlattenAdditiveChain :: ((0 - a) + ((0 - b) + (c + Log(c)))) => ((0 - a) + ((0 - b) + (c + Log(c))))` | 1 | 1 | `(y - z) + (Double.Log(y) - x)` |
| `DivideWithZeroOrOne :: ((2 * (Sin(1) ^' 2)) / 1) => (2 * (Sin(1) ^' 2))` | 1 | 0 | `2 / (Double.Sin(1) ** -2)` |
| `FlattenAdditiveChain :: ((0 - a) + ((0 - b) + (c / a))) => ((0 - a) + ((0 - b) + (c / b)))` | 1 | 1 | `(0.5 / z) - (z + x)` |
| `SubstractionWithZero(BinaryExpression, ConstantExpression, Expression) :: (0 - (c * a)) => (c * a)` | 1 | 0 | `(1 - (x * 0.5)) - (x ** -2)` |
| `SubstractionWithZero(BinaryExpression, ConstantExpression, Expression) :: (0 - (2 * (1 + a))) => (c * (1 + a))` | 1 | 0 | `y - (2 * (1 + y))` |
| `FlattenAdditiveChain :: ((0 - a) + ((0 - b) + (c / b))) => ((0 - a) + ((0 - b) + (c / a)))` | 1 | 1 | `(y * (0 - 1)) - (x - (z / x))` |
| `SubstractionWithZero(BinaryExpression, ConstantExpression, Expression) :: (0 - (c * (-1 + a))) => (2 * (-1 + a))` | 1 | 0 | `10 - (-((1 - x) * -2))` |
| `FlattenAdditiveChain :: ((0 - a) + ((0 - b) + (2 * (1 + (… - …))))) => ((0 - a) + ((0 - b) + (2 * (1 + (… - …)))))` | 1 | 1 | `((1 - x) * 2) - (z + x)` |
| `SubstractionWithZero(BinaryExpression, ConstantExpression, Expression) :: (((1 + (0 - Sin(…))) * Sin((a / a))) / 1) => ((1 + (0 - Sin((… / …)))) * Sin((a / a)))` | 1 | 0 | `(1 - Double.Sin(x / x)) / (1 / Double.Sin(x / x))` |
| `DivideWithZeroOrOne :: ((a * Cos(a)) / 1) => (a * Cos(a))` | 1 | 0 | `Double.Cos(z) / (1 / z)` |
| `DivideWithZeroOrOne :: ((a * Tan(c)) / 1) => (a * Tan(c))` | 1 | 0 | `y / (Double.Tan(-2) ** -1)` |
| `SubstractionWithZero(BinaryExpression, ConstantExpression, Expression) :: (c + (0 - (2 * (a + b)))) => (c * (1 + (a + b)))` | 1 | 0 | `-2 - (((0 - z) - x) * -2)` |
| `SubstractionWithZero(BinaryExpression, ConstantExpression, Expression) :: ((0 - (a / b)) + ((0 - (b / a)) + (a ^' c))) => ((0 - (a / b)) + ((0 - (b / a)) + (b ^' c)))` | 1 | 1 | `(-(x / y)) - ((-(x ** 3)) - (-(y / x)))` |
| `SubstractionWithZero(BinaryExpression, ConstantExpression, Expression) :: (((1 + (0 - Log(…))) * Log(a)) / 1) => ((1 + (0 - Log(a))) * Log(a))` | 1 | 0 | `(1 - Double.Log(x)) / (1 / Double.Log(x))` |
| `SubstractionWithZero(BinaryExpression, ConstantExpression, Expression) :: (0 - (c * (a / c))) => (c * (a / c))` | 1 | 0 | `z - ((x / 3) * 10)` |
| `DivideWithZeroOrOne :: ((Log(0) ^' 2) / 1) => (Log(0) ^' 2)` | 1 | 0 | `Double.Log(0) / (1 / Double.Log(0))` |
