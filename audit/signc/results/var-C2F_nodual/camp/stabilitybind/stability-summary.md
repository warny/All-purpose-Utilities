# Stability campaign (mission C3d.1)

Cases: 70785, at most 8 passes, strict structural comparison (no hash).

| Category | Cases |
|---|---:|
| error@1 | 2 |
| fixed@0 | 2958 |
| fixed@1 | 67623 |
| fixed@2 | 201 |
| fixed@3 | 1 |

First rule of the second pass that changes its input (cases not stable after one pass):

| Rule | Cases |
|---|---:|
| FlattenAdditiveChain | 76 |
| SubstractionWithZero(BinaryExpression, ConstantExpression, Expression) | 51 |
| DivideWithZeroOrOne | 48 |
| AdditionOfEqualsElements | 12 |
| AdditionOfConstants | 9 |
| MultiplicationOfEqualsElements(BinaryExpression, Expression, Expression) | 4 |
| (finalization) | 1 |
| MultiplicationWithZeroOrOne(BinaryExpression, ConstantExpression, Expression) | 1 |

Families (rule :: residue of the first pass => second pass, leaves abstracted), with a reduced example:

| Family | Cases | Cycles | Example |
|---|---:|---:|---|
| `FlattenAdditiveChain :: Lambda? => Lambda?` | 76 | 0 | `(x) => (1E+300 * 1E+300) - (x * 1E+300)` |
| `SubstractionWithZero(BinaryExpression, ConstantExpression, Expression) :: Lambda? => Lambda?` | 51 | 0 | `(x, y) => (1 - (-1 - (1E+300 - x))) - ((1E+300 - (0 - (0.5 - x))) - ((y * (1 - 0)) - (1E+300 * (1E+300 - y))))` |
| `DivideWithZeroOrOne :: Lambda? => Lambda?` | 48 | 0 | `(x) => (1 / 0) / (1 / x)` |
| `AdditionOfEqualsElements :: Lambda? => Lambda?` | 12 | 0 | `(x) => (x ** -1) + (x ** -1)` |
| `AdditionOfConstants :: Lambda? => Lambda?` | 9 | 0 | `(x, y) => (x * y) * y` |
| `MultiplicationOfEqualsElements(BinaryExpression, Expression, Expression) :: Lambda? => Lambda?` | 4 | 0 | `(x) => (2 ** x) + (2 ** x)` |
| `(finalization) :: Lambda? => Lambda?` | 1 | 0 | `(z, y, x) => ((Double.Sqrt(2) - ((Double.Sin(1) ** 2) + (Double.Cos(1) ** 2))) * 1E+300) + (((z / y) / ((x ** 2) * (x ** 3))) * 1E+300)` |
| `MultiplicationWithZeroOrOne(BinaryExpression, ConstantExpression, Expression) :: Lambda? => Lambda?` | 1 | 0 | `(x) => -(-2 * (Double.Tan(x) * (-1 / -2)))` |
