# Termination campaign

Cases: 66270 (corpus instantiations and 4000 nested compositions)

| Class | Cases |
|---|---:|
| normal | 66270 |

Largest visit count: 251 (`nested#3498 ((a - b) - c) - d | a=[a^b + c^d | a=1E+300,b=0,c=z,d=-1],b=[(a / b) / (c / d) | a=0.5,b=1E+300,c=-2,d=x],c=[a + b | a=0.5,b=y],d=[a^b + c^d | a=z,b=1,c=2,d=x]`)

| Anomaly signature | Cases |
|---|---:|

Rule applications over the campaign:

| Rule | Applications | Re-entries requested |
|---|---:|---:|
| SubstractionOfConstants | 31393 | 0 |
| FlattenAdditiveChain | 25384 | 81174 |
| DivisionOfConstants | 18243 | 0 |
| PowerOfConstants | 13304 | 0 |
| MultiplicationOfConstants | 8793 | 0 |
| AdditionOfConstants | 6806 | 0 |
| Multiplication(BinaryExpression, Expression, ConstantExpression) | 4071 | 174 |
| PowerByZeroOrOne | 3535 | 2639 |
| DivideWithZeroOrOne | 3240 | 0 |
| DivisionOfDivision(BinaryExpression, Expression, BinaryExpression) | 2878 | 5462 |
| MultiplicationWithZeroOrOne(BinaryExpression, ConstantExpression, Expression) | 2498 | 0 |
| DivisionOfDivision(BinaryExpression, BinaryExpression, Expression) | 2191 | 4092 |
| SubstractionWithAddition | 1851 | 3618 |
| PowerOfZeroOrOne | 1750 | 0 |
| DivisionOfDivision(BinaryExpression, BinaryExpression, BinaryExpression) | 1750 | 5220 |
| MultiplicationWithZeroOrOne(BinaryExpression, Expression, ConstantExpression) | 1737 | 0 |
| LogConversionMath | 1583 | 0 |
| DivideWithZero | 1539 | 0 |
| MultiplicationOfEqualsElements(BinaryExpression, Expression, Expression) | 1057 | 20722 |
| SubstractionWithZero(BinaryExpression, ConstantExpression, Expression) | 883 | 883 |
| SubstractionWithZero(BinaryExpression, Expression, ConstantExpression) | 836 | 0 |
| DivisionWithNegate(BinaryExpression, UnaryExpression, Expression) | 633 | 633 |
| DivisionWithNegate(BinaryExpression, Expression, UnaryExpression) | 486 | 486 |
| AdditionWithZero(BinaryExpression, Expression, ConstantExpression) | 467 | 467 |
| AdditionWithZero(BinaryExpression, ConstantExpression, Expression) | 447 | 0 |
| Multiplication(BinaryExpression, ConstantExpression, BinaryExpression) | 280 | 64 |
| SubstractionWithNegate(BinaryExpression, UnaryExpression, Expression) | 277 | 277 |
| SinConversionMath | 255 | 0 |
| CosConversionMath | 255 | 0 |
| SubstractionWithSubstraction | 221 | 442 |
| AdditionWithNegate(BinaryExpression, Expression, UnaryExpression) | 207 | 421 |
| MultiplicationWithNegate(BinaryExpression, Expression, UnaryExpression) | 193 | 193 |
| LogarithmSimplificationAddNumber | 186 | 186 |
| LogarithmSimplificationSubstractNumber | 173 | 173 |
| AdditionWithNegate(BinaryExpression, UnaryExpression, Expression) | 166 | 290 |
| AdditionOfEqualsElements | 150 | 20237 |
| MultiplicationOfEqualsElements(BinaryExpression, Expression, BinaryExpression) | 142 | 142 |
| MultiplicationOfEqualsElements(BinaryExpression, BinaryExpression, Expression) | 135 | 135 |
| SubstractionOfEqualsElements | 111 | 36133 |
| DivisionOfCosAndSinNumber | 91 | 135 |
| AdditionOfCos2andSin2Number | 82 | 126 |
| MultiplicationWithNegate(BinaryExpression, UnaryExpression, Expression) | 59 | 59 |
| SubstractionWithNegate(BinaryExpression, Expression, UnaryExpression) | 46 | 46 |
| Multiplication(BinaryExpression, BinaryExpression, BinaryExpression) | 6 | 6 |
| TanConversionMath | 1 | 0 |
