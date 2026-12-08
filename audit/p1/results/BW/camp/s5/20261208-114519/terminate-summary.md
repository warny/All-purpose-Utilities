# Termination campaign

Cases: 66270 (corpus instantiations and 4000 nested compositions)

| Class | Cases |
|---|---:|
| normal | 66270 |

Largest visit count: 340 (`nested#1485 a*x + (1-a)*x | a=[a^b + c^d | a=-1,b=y,c=x,d=-1],x=[(a / b) / (c / d) | a=-1,b=0.5,c=-1,d=x]`)

| Anomaly signature | Cases |
|---|---:|

Rule applications over the campaign:

| Rule | Applications | Re-entries requested |
|---|---:|---:|
| SubstractionOfConstants | 31393 | 0 |
| FlattenAdditiveChain | 25400 | 81214 |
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
| SubstractionWithAddition | 1851 | 3620 |
| PowerOfZeroOrOne | 1750 | 0 |
| DivisionOfDivision(BinaryExpression, BinaryExpression, BinaryExpression) | 1750 | 5220 |
| MultiplicationWithZeroOrOne(BinaryExpression, Expression, ConstantExpression) | 1737 | 0 |
| LogConversionMath | 1583 | 0 |
| DivideWithZero | 1539 | 0 |
| MultiplicationOfEqualsElements(BinaryExpression, Expression, Expression) | 1057 | 20796 |
| SubstractionWithZero(BinaryExpression, ConstantExpression, Expression) | 885 | 885 |
| SubstractionWithZero(BinaryExpression, Expression, ConstantExpression) | 836 | 0 |
| DivisionWithNegate(BinaryExpression, UnaryExpression, Expression) | 640 | 640 |
| DivisionWithNegate(BinaryExpression, Expression, UnaryExpression) | 491 | 491 |
| AdditionWithZero(BinaryExpression, Expression, ConstantExpression) | 467 | 467 |
| AdditionWithZero(BinaryExpression, ConstantExpression, Expression) | 447 | 0 |
| SubstractionWithNegate(BinaryExpression, UnaryExpression, Expression) | 287 | 287 |
| Multiplication(BinaryExpression, ConstantExpression, BinaryExpression) | 280 | 64 |
| SinConversionMath | 255 | 0 |
| CosConversionMath | 255 | 0 |
| SubstractionWithSubstraction | 221 | 442 |
| AdditionWithNegate(BinaryExpression, Expression, UnaryExpression) | 213 | 433 |
| MultiplicationWithNegate(BinaryExpression, Expression, UnaryExpression) | 201 | 201 |
| LogarithmSimplificationAddNumber | 186 | 186 |
| LogarithmSimplificationSubstractNumber | 173 | 173 |
| AdditionWithNegate(BinaryExpression, UnaryExpression, Expression) | 172 | 309 |
| AdditionOfEqualsElements | 149 | 20233 |
| MultiplicationOfEqualsElements(BinaryExpression, Expression, BinaryExpression) | 142 | 142 |
| MultiplicationOfEqualsElements(BinaryExpression, BinaryExpression, Expression) | 135 | 135 |
| SubstractionOfEqualsElements | 113 | 36110 |
| DivisionOfCosAndSinNumber | 91 | 135 |
| AdditionOfCos2andSin2Number | 82 | 126 |
| MultiplicationWithNegate(BinaryExpression, UnaryExpression, Expression) | 60 | 60 |
| SubstractionWithNegate(BinaryExpression, Expression, UnaryExpression) | 50 | 50 |
| Multiplication(BinaryExpression, BinaryExpression, BinaryExpression) | 6 | 6 |
| TanConversionMath | 1 | 0 |
