# Rule inventory

Rules in plan order (76). Columns: re-entry (`TransformCore`, `TransformCoreWithPreparedOperands`), comparer calls, effect analysis, operator guards, constant folding, node factories (transitively through the simplifier's private helpers).

| # | Rule | Node | Parameter constraints | Location | Re-entry | Comparer | Effects | Guards | Folding | Builds |
|---:|---|---|---|---|---|---|---|---|---|---|
| 0 | `AdditionWithZero(BinaryExpression, Expression, ConstantExpression)` | Add | Expression; ConstantExpression [ConstantNumeric([0])] | ExpressionSimplifier.cs:1058 | TransformCore | — | — | IsConstantPair, IsOrdinaryBinaryArithmetic | NumericValueEquals | — |
| 1 | `AdditionWithZero(BinaryExpression, ConstantExpression, Expression)` | Add | ConstantExpression [ConstantNumeric([0])]; Expression | ExpressionSimplifier.cs:1070 | — | — | — | IsConstantPair, IsOrdinaryBinaryArithmetic | NumericValueEquals | — |
| 2 | `SubstractionWithZero(BinaryExpression, Expression, ConstantExpression)` | Subtract | Expression; ConstantExpression [ConstantNumeric([0])] | ExpressionSimplifier.cs:1082 | — | — | — | IsConstantPair, IsOrdinaryBinaryArithmetic | NumericValueEquals | — |
| 3 | `SubstractionWithZero(BinaryExpression, ConstantExpression, Expression)` | Subtract | ConstantExpression [ConstantNumeric([0])]; Expression | ExpressionSimplifier.cs:1099 | TransformCore | — | — | IsConstantPair, IsOrdinaryBinaryArithmetic | NumericValueEquals | Negate |
| 4 | `MultiplicationWithZeroOrOne(BinaryExpression, Expression, ConstantExpression)` | Multiply | Expression; ConstantExpression [ConstantNumeric([0,1,-1])] | ExpressionSimplifier.cs:1115 | — | — | Analyze, IsInert, OperatorEffects | IsConstantPair, IsOrdinaryBinaryArithmetic, IsOrdinaryUnaryNegate, IsOrdinaryZeroConstant | FoldConstants, NumericValueEquals | Add, Constant, Multiply, Negate, Subtract |
| 5 | `MultiplicationWithZeroOrOne(BinaryExpression, ConstantExpression, Expression)` | Multiply | ConstantExpression [ConstantNumeric([0,1,-1])]; Expression | ExpressionSimplifier.cs:1132 | — | — | Analyze, IsInert, OperatorEffects | IsConstantPair, IsOrdinaryBinaryArithmetic, IsOrdinaryUnaryNegate, IsOrdinaryZeroConstant | FoldConstants, NumericValueEquals | Add, Constant, Multiply, Negate, Subtract |
| 6 | `DivideWithZeroOrOne` | Divide | Expression; ConstantExpression | ExpressionSimplifier.cs:1170 | — | — | Analyze, IsInert, OperatorEffects | IsOrdinaryBinaryArithmetic, IsOrdinaryUnaryNegate, IsOrdinaryZeroConstant, IsSignedIntegral | FoldConstants, NumericValueEquals | Add, Constant, Multiply, Negate, Subtract |
| 7 | `DivideWithZero` | Divide | ConstantExpression [ConstantNumeric([0])]; Expression | ExpressionSimplifier.cs:1195 | — | — | — | IsOrdinaryBinaryArithmetic | NumericValueEquals | — |
| 8 | `PowerOfZeroOrOne` | Power | ConstantExpression [ConstantNumeric([0,1])]; Expression | ExpressionSimplifier.cs:1215 | — | — | — | IsOrdinaryBinaryArithmetic | NumericValueEquals | — |
| 9 | `PowerByZeroOrOne` | Power | Expression; ConstantExpression | ExpressionSimplifier.cs:1246 | TransformCore | — | — | IsOrdinaryBinaryArithmetic | — | Constant, Divide, Power |
| 10 | `AdditionOfConstants` | Add | ConstantExpression [ConstantNumeric()]; ConstantExpression [ConstantNumeric()] | ExpressionSimplifier.cs:1264 | — | — | — | IsOrdinaryBinaryArithmetic | FoldConstants | Constant |
| 11 | `AdditionWithNegate(BinaryExpression, Expression, UnaryExpression)` | Add | Expression; UnaryExpression [ExpressionSignature(28)] | ExpressionSimplifier.cs:1274 | TransformCore, TransformCoreWithPreparedOperands | EqualsKeepingSimplifiedForms, RuleCandidatesEqualAfterSimplification, SimplifyForComparison, TryRuleFastPath | — | IsOrdinaryBinaryArithmetic, IsOrdinaryUnaryNegate | — | Add, Constant, Multiply, Subtract |
| 12 | `AdditionWithNegate(BinaryExpression, UnaryExpression, Expression)` | Add | UnaryExpression [ExpressionSignature(28)]; Expression | ExpressionSimplifier.cs:1298 | TransformCore, TransformCoreWithPreparedOperands | EqualsKeepingSimplifiedForms, RuleCandidatesEqualAfterSimplification, SimplifyForComparison, TryRuleFastPath | — | IsOrdinaryBinaryArithmetic, IsOrdinaryUnaryNegate | — | Add, Constant, Multiply, Subtract |
| 13 | `SubstractionWithNegate(BinaryExpression, Expression, UnaryExpression)` | Subtract | Expression; UnaryExpression [ExpressionSignature(28)] | ExpressionSimplifier.cs:1431 | TransformCore | — | — | IsOrdinaryBinaryArithmetic, IsOrdinaryUnaryNegate | — | Add |
| 14 | `SubstractionWithNegate(BinaryExpression, UnaryExpression, Expression)` | Subtract | UnaryExpression [ExpressionSignature(28)]; Expression | ExpressionSimplifier.cs:1442 | TransformCore | — | — | IsOrdinaryBinaryArithmetic, IsOrdinaryUnaryNegate | — | Add, Negate |
| 15 | `NegateWithSubstraction` | Negate | BinaryExpression [ExpressionSignature(42)] | ExpressionSimplifier.cs:1453 | TransformCore | — | — | IsOrdinaryBinaryArithmetic, IsOrdinaryUnaryNegate | — | Add, Negate |
| 16 | `SubstractionWithAddition` | Subtract | Expression; BinaryExpression [ExpressionSignature(0)] | ExpressionSimplifier.cs:1470 | TransformCoreWithPreparedOperands | — | Analyze, IsInert, OperatorEffects | IsOrdinaryBinaryArithmetic, IsOrdinaryUnaryNegate, IsOrdinaryZeroConstant | FoldConstants, NumericValueEquals | Add, Constant, Multiply, Negate, Subtract |
| 17 | `SubstractionWithSubstraction` | Subtract | Expression; BinaryExpression [ExpressionSignature(42)] | ExpressionSimplifier.cs:1485 | TransformCoreWithPreparedOperands | — | Analyze, IsInert, OperatorEffects | IsOrdinaryBinaryArithmetic, IsOrdinaryUnaryNegate, IsOrdinaryZeroConstant | FoldConstants, NumericValueEquals | Add, Constant, Multiply, Negate, Subtract |
| 18 | `SubstractionOfConstants` | Subtract | ConstantExpression [ConstantNumeric()]; ConstantExpression [ConstantNumeric()] | ExpressionSimplifier.cs:1575 | — | — | — | IsOrdinaryBinaryArithmetic | FoldConstants | Constant |
| 19 | `AdditionOfEqualsElements` | Add | Expression; Expression | ExpressionSimplifier.cs:1983 | — | FactorEqualityProbe..ctor, FactorEqualityProbe.AnyArgumentMightInvokeUserCodeWhenSimplified, FactorEqualityProbe.Equals, FactorEqualityProbe.EqualsCore, FactorEqualityProbe.GetOrSimplify, FactorEqualityProbe.GetOrSimplifyObserved, FactorEqualityProbe.IsCacheable, FactorEqualityProbe.MightInvokeUserCodeWhenSimplified, IsKnownSafeConstantValue, RuleCandidatesEqualAfterSimplification, SimplifyForComparison, TryRuleFastPath, get_CurrentComparisonOrigin, get_IsDiagnosticCaptureActive, get_UserCodeInvocationCount, set_CurrentComparisonOrigin | Analyze, IsInert, OperatorEffects | IsConstantPair, IsOrdinaryAdditiveNode, IsOrdinaryBinaryArithmetic, IsOrdinaryUnaryNegate | AggregateFactoredCoefficient, BuildFactoredProduct, FoldConstants, NumericValueEquals, TryFoldFactoredCoefficient | Add, Constant, Multiply, Negate, Subtract |
| 20 | `SubstractionOfEqualsElements` | Subtract | Expression; Expression | ExpressionSimplifier.cs:2076 | — | FactorEqualityProbe..ctor, FactorEqualityProbe.AnyArgumentMightInvokeUserCodeWhenSimplified, FactorEqualityProbe.Equals, FactorEqualityProbe.EqualsCore, FactorEqualityProbe.GetOrSimplify, FactorEqualityProbe.GetOrSimplifyObserved, FactorEqualityProbe.IsCacheable, FactorEqualityProbe.MightInvokeUserCodeWhenSimplified, IsKnownSafeConstantValue, RuleCandidatesEqualAfterSimplification, SimplifyForComparison, TryRuleFastPath, get_CurrentComparisonOrigin, get_IsDiagnosticCaptureActive, get_UserCodeInvocationCount, set_CurrentComparisonOrigin | Analyze, IsInert | IsConstantPair, IsOrdinaryAdditiveNode, IsOrdinaryBinaryArithmetic, IsOrdinaryUnaryNegate | AggregateFactoredCoefficient, BuildFactoredProduct, FoldConstants, NumericValueEquals, TryFoldFactoredCoefficient | Add, Constant, Multiply, Negate, Subtract |
| 21 | `MultiplicationOfConstants` | Multiply | ConstantExpression [ConstantNumeric()]; ConstantExpression [ConstantNumeric()] | ExpressionSimplifier.cs:2435 | — | — | — | IsOrdinaryBinaryArithmetic | FoldConstants | Constant |
| 22 | `Multiplication(BinaryExpression, Expression, ConstantExpression)` | Multiply | Expression; ConstantExpression [ConstantNumeric()] | ExpressionSimplifier.cs:2450 | TransformCoreWithPreparedOperands | — | — | IsConstantPair, IsOrdinaryBinaryArithmetic, IsOrdinaryUnaryNegate | NumericValueEquals | Multiply |
| 23 | `Multiplication(BinaryExpression, ConstantExpression, BinaryExpression)` | Multiply | ConstantExpression [ConstantNumeric()]; BinaryExpression [ExpressionSignature(26)] | ExpressionSimplifier.cs:2463 | TransformCoreWithPreparedOperands | — | — | IsOrdinaryBinaryArithmetic, IsOrdinaryUnaryNegate | FoldConstants, NumericValueEquals | Constant, Multiply |
| 24 | `Multiplication(BinaryExpression, BinaryExpression, BinaryExpression)` | Multiply | BinaryExpression [ExpressionSignature(26)]; BinaryExpression [ExpressionSignature(26)] | ExpressionSimplifier.cs:2483 | TransformCore, TransformCoreWithPreparedOperands | — | — | IsOrdinaryBinaryArithmetic, IsOrdinaryUnaryNegate | FoldConstants, NumericValueEquals | Constant, Multiply |
| 25 | `DivisionOfConstants` | Divide | ConstantExpression [ConstantNumeric()]; ConstantExpression [ConstantNumeric()] | ExpressionSimplifier.cs:2535 | — | — | — | IsOrdinaryBinaryArithmetic | FoldConstants | Constant |
| 26 | `MultiplicationWithNegate(BinaryExpression, Expression, UnaryExpression)` | Multiply | Expression; UnaryExpression [ExpressionSignature(28)] | ExpressionSimplifier.cs:2544 | TransformCore | — | Analyze, IsInert, OperatorEffects | IsOrdinaryBinaryArithmetic, IsOrdinaryUnaryNegate, IsOrdinaryZeroConstant | FoldConstants, NumericValueEquals | Add, Constant, Multiply, Negate, Subtract |
| 27 | `MultiplicationWithNegate(BinaryExpression, UnaryExpression, Expression)` | Multiply | UnaryExpression [ExpressionSignature(28)]; Expression | ExpressionSimplifier.cs:2557 | TransformCore | — | Analyze, IsInert, OperatorEffects | IsOrdinaryBinaryArithmetic, IsOrdinaryUnaryNegate, IsOrdinaryZeroConstant | FoldConstants, NumericValueEquals | Add, Constant, Multiply, Negate, Subtract |
| 28 | `DivisionWithNegate(BinaryExpression, Expression, UnaryExpression)` | Divide | Expression; UnaryExpression [ExpressionSignature(28)] | ExpressionSimplifier.cs:2574 | TransformCore | — | Analyze, IsInert, OperatorEffects | IsOrdinaryBinaryArithmetic, IsOrdinaryUnaryNegate, IsOrdinaryZeroConstant, IsSignedIntegral | FoldConstants, NumericValueEquals | Add, Constant, Divide, Multiply, Negate, Subtract |
| 29 | `DivisionWithNegate(BinaryExpression, UnaryExpression, Expression)` | Divide | UnaryExpression [ExpressionSignature(28)]; Expression | ExpressionSimplifier.cs:2593 | TransformCore | — | Analyze, IsInert, OperatorEffects | IsOrdinaryBinaryArithmetic, IsOrdinaryUnaryNegate, IsOrdinaryZeroConstant, IsSignedIntegral | FoldConstants, NumericValueEquals | Add, Constant, Divide, Multiply, Negate, Subtract |
| 30 | `MultiplicationOfEqualsElements(BinaryExpression, BinaryExpression, Expression)` | Multiply | BinaryExpression [ExpressionSignature(26)]; Expression | ExpressionSimplifier.cs:2607 | TransformCore | — | — | IsOrdinaryBinaryArithmetic | — | Multiply |
| 31 | `MultiplicationOfEqualsElements(BinaryExpression, Expression, BinaryExpression)` | Multiply | Expression; BinaryExpression [ExpressionSignature(26)] | ExpressionSimplifier.cs:2642 | TransformCore | — | — | IsOrdinaryBinaryArithmetic | — | Multiply |
| 32 | `MultiplicationOfEqualsElements(BinaryExpression, Expression, Expression)` | Multiply | Expression; Expression | ExpressionSimplifier.cs:2677 | TransformCore | RuleCandidatesEqual, get_CurrentComparisonOrigin, get_IsDiagnosticCaptureActive, set_CurrentComparisonOrigin | — | IsOrdinaryBinaryArithmetic | — | Add, Constant, Power |
| 33 | `DivisionOfDivision(BinaryExpression, BinaryExpression, BinaryExpression)` | Divide | BinaryExpression [ExpressionSignature(12)]; BinaryExpression [ExpressionSignature(12)] | ExpressionSimplifier.cs:2750 | TransformCore, TransformCoreWithPreparedOperands | — | — | IsOrdinaryBinaryArithmetic, IsOrdinaryFieldDivision, IsOrdinaryUnaryNegate, IsOrdinaryZeroConstant, IsZeroDivisorOutsideFieldDomain | NumericValueEquals | Divide, Multiply |
| 34 | `DivisionOfDivision(BinaryExpression, Expression, BinaryExpression)` | Divide | Expression; BinaryExpression [ExpressionSignature(12)] | ExpressionSimplifier.cs:2765 | TransformCore, TransformCoreWithPreparedOperands | — | — | IsOrdinaryBinaryArithmetic, IsOrdinaryFieldDivision, IsOrdinaryUnaryNegate, IsOrdinaryZeroConstant, IsZeroDivisorOutsideFieldDomain | NumericValueEquals | Divide, Multiply |
| 35 | `DivisionOfDivision(BinaryExpression, BinaryExpression, Expression)` | Divide | BinaryExpression [ExpressionSignature(12)]; Expression | ExpressionSimplifier.cs:2780 | TransformCore, TransformCoreWithPreparedOperands | — | — | IsOrdinaryBinaryArithmetic, IsOrdinaryFieldDivision, IsOrdinaryUnaryNegate, IsOrdinaryZeroConstant, IsZeroDivisorOutsideFieldDomain | NumericValueEquals | Divide, Multiply |
| 36 | `PowerOfConstants` | Power | ConstantExpression [ConstantNumeric()]; ConstantExpression [ConstantNumeric()] | ExpressionSimplifier.cs:2903 | — | — | — | IsOrdinaryBinaryArithmetic | — | Constant |
| 37 | `InvokeExpression` | Invoke |  | ExpressionSimplifier.cs:2927 | TransformCore | — | — | — | — | — |
| 38 | `PowerConvertionNumber1` | Call | Expression; Expression | ExpressionSimplifier.INumber.cs:22 | TransformCore | — | — | — | — | Power |
| 39 | `PowerConvertionNumber2` | Call | Expression; Expression | ExpressionSimplifier.INumber.cs:35 | TransformCore | — | — | — | — | Power |
| 40 | `LogarithmSimplificationAddNumber` | Add | MethodCallExpression [ExpressionCallSignature(System.Double,Log)]; MethodCallExpression [ExpressionCallSignature(System.Double,Log)] | ExpressionSimplifier.INumber.cs:53 | TransformCore | — | — | CanCombineUnaryLogCalls, IsOrdinaryBinaryArithmetic | — | Call, Multiply |
| 41 | `LogarithmSimplificationSubstractNumber` | Subtract | MethodCallExpression [ExpressionCallSignature(System.Double,Log)]; MethodCallExpression [ExpressionCallSignature(System.Double,Log)] | ExpressionSimplifier.INumber.cs:74 | TransformCore | — | — | CanCombineUnaryLogCalls, IsOrdinaryBinaryArithmetic | — | Call, Divide |
| 42 | `Logarithm10SimplificationAddNumber` | Add | MethodCallExpression [ExpressionCallSignature(System.Double,Log10)]; MethodCallExpression [ExpressionCallSignature(System.Double,Log10)] | ExpressionSimplifier.INumber.cs:95 | TransformCore | — | — | CanCombineUnaryLogCalls, IsOrdinaryBinaryArithmetic | — | Call, Multiply |
| 43 | `Logarithm10SimplificationSubstractNumber` | Subtract | MethodCallExpression [ExpressionCallSignature(System.Double,Log10)]; MethodCallExpression [ExpressionCallSignature(System.Double,Log10)] | ExpressionSimplifier.INumber.cs:116 | TransformCore | — | — | CanCombineUnaryLogCalls, IsOrdinaryBinaryArithmetic | — | Call, Divide |
| 44 | `AdditionOfCos2andSin2Number` | Add | BinaryExpression [ExpressionSignature(39)]; BinaryExpression [ExpressionSignature(39)] | ExpressionSimplifier.INumber.cs:235 | — | RuleCandidatesEqual | — | IsOrdinaryBinaryArithmetic | — | Constant |
| 45 | `DivisionOfCosAndSinNumber` | Divide | MethodCallExpression [ExpressionCallSignature(System.Numerics.ITrigonometricFunctions`1[TSelf],Sin)]; MethodCallExpression [ExpressionCallSignature(System.Numerics.ITrigonometricFunctions`1[TSelf],Cos)] | ExpressionSimplifier.INumber.cs:296 | — | RuleCandidatesEqual | — | IsOrdinaryBinaryArithmetic | — | Call |
| 46 | `DivisionOfSinAndCosNumber` | Divide | MethodCallExpression [ExpressionCallSignature(System.Numerics.ITrigonometricFunctions`1[TSelf],Cos)]; MethodCallExpression [ExpressionCallSignature(System.Numerics.ITrigonometricFunctions`1[TSelf],Sin)] | ExpressionSimplifier.INumber.cs:317 | — | RuleCandidatesEqual | — | IsOrdinaryBinaryArithmetic | — | Call, Constant, Divide |
| 47 | `MultiplicationOfCosAndTanNumber` | Multiply | MethodCallExpression [ExpressionCallSignature(System.Numerics.ITrigonometricFunctions`1[TSelf],Cos)]; MethodCallExpression [ExpressionCallSignature(System.Numerics.ITrigonometricFunctions`1[TSelf],Tan)] | ExpressionSimplifier.INumber.cs:338 | — | RuleCandidatesEqual | — | IsOrdinaryBinaryArithmetic | — | Call |
| 48 | `MultiplicationOfTanAndCosNumber` | Multiply | MethodCallExpression [ExpressionCallSignature(System.Numerics.ITrigonometricFunctions`1[TSelf],Tan)]; MethodCallExpression [ExpressionCallSignature(System.Numerics.ITrigonometricFunctions`1[TSelf],Cos)] | ExpressionSimplifier.INumber.cs:359 | — | RuleCandidatesEqual | — | IsOrdinaryBinaryArithmetic | — | Call |
| 49 | `DivisionOfSinAndTanNumber` | Divide | MethodCallExpression [ExpressionCallSignature(System.Numerics.ITrigonometricFunctions`1[TSelf],Sin)]; MethodCallExpression [ExpressionCallSignature(System.Numerics.ITrigonometricFunctions`1[TSelf],Tan)] | ExpressionSimplifier.INumber.cs:381 | — | RuleCandidatesEqual | — | IsOrdinaryBinaryArithmetic | — | Call |
| 50 | `PowerConversionMath` | Call | Expression; Expression | ExpressionSimplifier.Math.cs:32 | TransformCore | — | — | — | — | Power |
| 51 | `SignConversionMath` | Call | Expression[] | ExpressionSimplifier.Math.cs:206 | — | — | — | — | — | Call, Convert |
| 52 | `MinConversionMath` | Call | Expression[] | ExpressionSimplifier.Math.cs:213 | — | — | — | — | — | Call, Convert |
| 53 | `MaxConversionMath` | Call | Expression[] | ExpressionSimplifier.Math.cs:220 | — | — | — | — | — | Call, Convert |
| 54 | `ClampConversionMath` | Call | Expression[] | ExpressionSimplifier.Math.cs:227 | — | — | — | — | — | Call, Convert |
| 55 | `AbsConversionMath` | Call | Expression[] | ExpressionSimplifier.Math.cs:234 | — | — | — | — | — | Call, Convert |
| 56 | `RoundConversionMath` | Call | Expression[] | ExpressionSimplifier.Math.cs:243 | — | — | — | — | — | Call, Convert |
| 57 | `FloorConversionMath` | Call | Expression[] | ExpressionSimplifier.Math.cs:250 | — | — | — | — | — | Call, Convert |
| 58 | `CeilingConversionMath` | Call | Expression[] | ExpressionSimplifier.Math.cs:257 | — | — | — | — | — | Call, Convert |
| 59 | `SqrtConversionMath` | Call | Expression[] | ExpressionSimplifier.Math.cs:264 | — | — | — | — | — | Call, Convert |
| 60 | `CbrtConversionMath` | Call | Expression[] | ExpressionSimplifier.Math.cs:271 | — | — | — | — | — | Call, Convert |
| 61 | `LogConversionMath` | Call | Expression[] | ExpressionSimplifier.Math.cs:278 | — | — | — | — | — | Call, Convert |
| 62 | `Log2ConversionMath` | Call | Expression[] | ExpressionSimplifier.Math.cs:285 | — | — | — | — | — | Call, Convert |
| 63 | `Log10ConversionMath` | Call | Expression[] | ExpressionSimplifier.Math.cs:292 | — | — | — | — | — | Call, Convert |
| 64 | `CosConversionMath` | Call | Expression[] | ExpressionSimplifier.Math.cs:299 | — | — | — | — | — | Call, Convert |
| 65 | `SinConversionMath` | Call | Expression[] | ExpressionSimplifier.Math.cs:306 | — | — | — | — | — | Call, Convert |
| 66 | `TanConversionMath` | Call | Expression[] | ExpressionSimplifier.Math.cs:313 | — | — | — | — | — | Call, Convert |
| 67 | `ACosConversionMath` | Call | Expression[] | ExpressionSimplifier.Math.cs:320 | — | — | — | — | — | Call, Convert |
| 68 | `ASinConversionMath` | Call | Expression[] | ExpressionSimplifier.Math.cs:327 | — | — | — | — | — | Call, Convert |
| 69 | `ATanConversionMath` | Call | Expression[] | ExpressionSimplifier.Math.cs:334 | — | — | — | — | — | Call, Convert |
| 70 | `CoshConversionMath` | Call | Expression[] | ExpressionSimplifier.Math.cs:341 | — | — | — | — | — | Call, Convert |
| 71 | `SinhConversionMath` | Call | Expression[] | ExpressionSimplifier.Math.cs:348 | — | — | — | — | — | Call, Convert |
| 72 | `TanhConversionMath` | Call | Expression[] | ExpressionSimplifier.Math.cs:355 | — | — | — | — | — | Call, Convert |
| 73 | `ACoshConversionMath` | Call | Expression[] | ExpressionSimplifier.Math.cs:362 | — | — | — | — | — | Call, Convert |
| 74 | `ASinhConversionMath` | Call | Expression[] | ExpressionSimplifier.Math.cs:369 | — | — | — | — | — | Call, Convert |
| 75 | `ATanhConversionMath` | Call | Expression[] | ExpressionSimplifier.Math.cs:376 | — | — | — | — | — | Call, Convert |

## Static may-reach graph

Edges A → B when A re-enters the engine on a node type B is declared on (B may then run on the rebuilt node). Every rule that compares operands reaches the pseudo-node `(comparer simplification)`, which reaches every rule.


### Static graph without the comparer node

| Component | Size | Members |
|---:|---:|---|
| 1 | 29 | `AdditionWithNegate(BinaryExpression, Expression, UnaryExpression)`, `AdditionWithNegate(BinaryExpression, UnaryExpression, Expression)`, `DivisionOfDivision(BinaryExpression, BinaryExpression, BinaryExpression)`, `DivisionOfDivision(BinaryExpression, BinaryExpression, Expression)`, `DivisionOfDivision(BinaryExpression, Expression, BinaryExpression)`, `DivisionWithNegate(BinaryExpression, Expression, UnaryExpression)`, `DivisionWithNegate(BinaryExpression, UnaryExpression, Expression)`, `Logarithm10SimplificationAddNumber`, `Logarithm10SimplificationSubstractNumber`, `LogarithmSimplificationAddNumber`, `LogarithmSimplificationSubstractNumber`, `Multiplication(BinaryExpression, BinaryExpression, BinaryExpression)`, `Multiplication(BinaryExpression, ConstantExpression, BinaryExpression)`, `Multiplication(BinaryExpression, Expression, ConstantExpression)`, `MultiplicationOfEqualsElements(BinaryExpression, BinaryExpression, Expression)`, `MultiplicationOfEqualsElements(BinaryExpression, Expression, BinaryExpression)`, `MultiplicationOfEqualsElements(BinaryExpression, Expression, Expression)`, `MultiplicationWithNegate(BinaryExpression, Expression, UnaryExpression)`, `MultiplicationWithNegate(BinaryExpression, UnaryExpression, Expression)`, `NegateWithSubstraction`, `PowerByZeroOrOne`, `PowerConversionMath`, `PowerConvertionNumber1`, `PowerConvertionNumber2`, `SubstractionWithAddition`, `SubstractionWithNegate(BinaryExpression, Expression, UnaryExpression)`, `SubstractionWithNegate(BinaryExpression, UnaryExpression, Expression)`, `SubstractionWithSubstraction`, `SubstractionWithZero(BinaryExpression, ConstantExpression, Expression)` |

### Static graph with the comparer node

| Component | Size | Members |
|---:|---:|---|
| 1 | 38 | `(comparer simplification)`, `AdditionOfCos2andSin2Number`, `AdditionOfEqualsElements`, `AdditionWithNegate(BinaryExpression, Expression, UnaryExpression)`, `AdditionWithNegate(BinaryExpression, UnaryExpression, Expression)`, `DivisionOfCosAndSinNumber`, `DivisionOfDivision(BinaryExpression, BinaryExpression, BinaryExpression)`, `DivisionOfDivision(BinaryExpression, BinaryExpression, Expression)`, `DivisionOfDivision(BinaryExpression, Expression, BinaryExpression)`, `DivisionOfSinAndCosNumber`, `DivisionOfSinAndTanNumber`, `DivisionWithNegate(BinaryExpression, Expression, UnaryExpression)`, `DivisionWithNegate(BinaryExpression, UnaryExpression, Expression)`, `Logarithm10SimplificationAddNumber`, `Logarithm10SimplificationSubstractNumber`, `LogarithmSimplificationAddNumber`, `LogarithmSimplificationSubstractNumber`, `Multiplication(BinaryExpression, BinaryExpression, BinaryExpression)`, `Multiplication(BinaryExpression, ConstantExpression, BinaryExpression)`, `Multiplication(BinaryExpression, Expression, ConstantExpression)`, `MultiplicationOfCosAndTanNumber`, `MultiplicationOfEqualsElements(BinaryExpression, BinaryExpression, Expression)`, `MultiplicationOfEqualsElements(BinaryExpression, Expression, BinaryExpression)`, `MultiplicationOfEqualsElements(BinaryExpression, Expression, Expression)`, `MultiplicationOfTanAndCosNumber`, `MultiplicationWithNegate(BinaryExpression, Expression, UnaryExpression)`, `MultiplicationWithNegate(BinaryExpression, UnaryExpression, Expression)`, `NegateWithSubstraction`, `PowerByZeroOrOne`, `PowerConversionMath`, `PowerConvertionNumber1`, `PowerConvertionNumber2`, `SubstractionOfEqualsElements`, `SubstractionWithAddition`, `SubstractionWithNegate(BinaryExpression, Expression, UnaryExpression)`, `SubstractionWithNegate(BinaryExpression, UnaryExpression, Expression)`, `SubstractionWithSubstraction`, `SubstractionWithZero(BinaryExpression, ConstantExpression, Expression)` |

| Rule | Static successors (without the comparer) |
|---|---|
| `SubstractionWithZero(BinaryExpression, ConstantExpression, Expression)` | `NegateWithSubstraction` |
| `PowerByZeroOrOne` | `DivideWithZero`, `DivideWithZeroOrOne`, `DivisionOfConstants`, `DivisionOfCosAndSinNumber`, `DivisionOfDivision(BinaryExpression, BinaryExpression, BinaryExpression)`, `DivisionOfDivision(BinaryExpression, BinaryExpression, Expression)`, `DivisionOfDivision(BinaryExpression, Expression, BinaryExpression)`, `DivisionOfSinAndCosNumber`, `DivisionOfSinAndTanNumber`, `DivisionWithNegate(BinaryExpression, Expression, UnaryExpression)`, `DivisionWithNegate(BinaryExpression, UnaryExpression, Expression)`, `PowerByZeroOrOne`, `PowerOfConstants`, `PowerOfZeroOrOne` |
| `AdditionWithNegate(BinaryExpression, Expression, UnaryExpression)` | `AdditionOfConstants`, `AdditionOfCos2andSin2Number`, `AdditionOfEqualsElements`, `AdditionWithNegate(BinaryExpression, Expression, UnaryExpression)`, `AdditionWithNegate(BinaryExpression, UnaryExpression, Expression)`, `AdditionWithZero(BinaryExpression, ConstantExpression, Expression)`, `AdditionWithZero(BinaryExpression, Expression, ConstantExpression)`, `Logarithm10SimplificationAddNumber`, `Logarithm10SimplificationSubstractNumber`, `LogarithmSimplificationAddNumber`, `LogarithmSimplificationSubstractNumber`, `Multiplication(BinaryExpression, BinaryExpression, BinaryExpression)`, `Multiplication(BinaryExpression, ConstantExpression, BinaryExpression)`, `Multiplication(BinaryExpression, Expression, ConstantExpression)`, `MultiplicationOfConstants`, `MultiplicationOfCosAndTanNumber`, `MultiplicationOfEqualsElements(BinaryExpression, BinaryExpression, Expression)`, `MultiplicationOfEqualsElements(BinaryExpression, Expression, BinaryExpression)`, `MultiplicationOfEqualsElements(BinaryExpression, Expression, Expression)`, `MultiplicationOfTanAndCosNumber`, `MultiplicationWithNegate(BinaryExpression, Expression, UnaryExpression)`, `MultiplicationWithNegate(BinaryExpression, UnaryExpression, Expression)`, `MultiplicationWithZeroOrOne(BinaryExpression, ConstantExpression, Expression)`, `MultiplicationWithZeroOrOne(BinaryExpression, Expression, ConstantExpression)`, `SubstractionOfConstants`, `SubstractionOfEqualsElements`, `SubstractionWithAddition`, `SubstractionWithNegate(BinaryExpression, Expression, UnaryExpression)`, `SubstractionWithNegate(BinaryExpression, UnaryExpression, Expression)`, `SubstractionWithSubstraction`, `SubstractionWithZero(BinaryExpression, ConstantExpression, Expression)`, `SubstractionWithZero(BinaryExpression, Expression, ConstantExpression)` |
| `AdditionWithNegate(BinaryExpression, UnaryExpression, Expression)` | `AdditionOfConstants`, `AdditionOfCos2andSin2Number`, `AdditionOfEqualsElements`, `AdditionWithNegate(BinaryExpression, Expression, UnaryExpression)`, `AdditionWithNegate(BinaryExpression, UnaryExpression, Expression)`, `AdditionWithZero(BinaryExpression, ConstantExpression, Expression)`, `AdditionWithZero(BinaryExpression, Expression, ConstantExpression)`, `Logarithm10SimplificationAddNumber`, `Logarithm10SimplificationSubstractNumber`, `LogarithmSimplificationAddNumber`, `LogarithmSimplificationSubstractNumber`, `Multiplication(BinaryExpression, BinaryExpression, BinaryExpression)`, `Multiplication(BinaryExpression, ConstantExpression, BinaryExpression)`, `Multiplication(BinaryExpression, Expression, ConstantExpression)`, `MultiplicationOfConstants`, `MultiplicationOfCosAndTanNumber`, `MultiplicationOfEqualsElements(BinaryExpression, BinaryExpression, Expression)`, `MultiplicationOfEqualsElements(BinaryExpression, Expression, BinaryExpression)`, `MultiplicationOfEqualsElements(BinaryExpression, Expression, Expression)`, `MultiplicationOfTanAndCosNumber`, `MultiplicationWithNegate(BinaryExpression, Expression, UnaryExpression)`, `MultiplicationWithNegate(BinaryExpression, UnaryExpression, Expression)`, `MultiplicationWithZeroOrOne(BinaryExpression, ConstantExpression, Expression)`, `MultiplicationWithZeroOrOne(BinaryExpression, Expression, ConstantExpression)`, `SubstractionOfConstants`, `SubstractionOfEqualsElements`, `SubstractionWithAddition`, `SubstractionWithNegate(BinaryExpression, Expression, UnaryExpression)`, `SubstractionWithNegate(BinaryExpression, UnaryExpression, Expression)`, `SubstractionWithSubstraction`, `SubstractionWithZero(BinaryExpression, ConstantExpression, Expression)`, `SubstractionWithZero(BinaryExpression, Expression, ConstantExpression)` |
| `SubstractionWithNegate(BinaryExpression, Expression, UnaryExpression)` | `AdditionOfConstants`, `AdditionOfCos2andSin2Number`, `AdditionOfEqualsElements`, `AdditionWithNegate(BinaryExpression, Expression, UnaryExpression)`, `AdditionWithNegate(BinaryExpression, UnaryExpression, Expression)`, `AdditionWithZero(BinaryExpression, ConstantExpression, Expression)`, `AdditionWithZero(BinaryExpression, Expression, ConstantExpression)`, `Logarithm10SimplificationAddNumber`, `LogarithmSimplificationAddNumber` |
| `SubstractionWithNegate(BinaryExpression, UnaryExpression, Expression)` | `AdditionOfConstants`, `AdditionOfCos2andSin2Number`, `AdditionOfEqualsElements`, `AdditionWithNegate(BinaryExpression, Expression, UnaryExpression)`, `AdditionWithNegate(BinaryExpression, UnaryExpression, Expression)`, `AdditionWithZero(BinaryExpression, ConstantExpression, Expression)`, `AdditionWithZero(BinaryExpression, Expression, ConstantExpression)`, `Logarithm10SimplificationAddNumber`, `LogarithmSimplificationAddNumber`, `NegateWithSubstraction` |
| `NegateWithSubstraction` | `AdditionOfConstants`, `AdditionOfCos2andSin2Number`, `AdditionOfEqualsElements`, `AdditionWithNegate(BinaryExpression, Expression, UnaryExpression)`, `AdditionWithNegate(BinaryExpression, UnaryExpression, Expression)`, `AdditionWithZero(BinaryExpression, ConstantExpression, Expression)`, `AdditionWithZero(BinaryExpression, Expression, ConstantExpression)`, `Logarithm10SimplificationAddNumber`, `LogarithmSimplificationAddNumber`, `NegateWithSubstraction` |
| `SubstractionWithAddition` | `AdditionOfConstants`, `AdditionOfCos2andSin2Number`, `AdditionOfEqualsElements`, `AdditionWithNegate(BinaryExpression, Expression, UnaryExpression)`, `AdditionWithNegate(BinaryExpression, UnaryExpression, Expression)`, `AdditionWithZero(BinaryExpression, ConstantExpression, Expression)`, `AdditionWithZero(BinaryExpression, Expression, ConstantExpression)`, `Logarithm10SimplificationAddNumber`, `Logarithm10SimplificationSubstractNumber`, `LogarithmSimplificationAddNumber`, `LogarithmSimplificationSubstractNumber`, `Multiplication(BinaryExpression, BinaryExpression, BinaryExpression)`, `Multiplication(BinaryExpression, ConstantExpression, BinaryExpression)`, `Multiplication(BinaryExpression, Expression, ConstantExpression)`, `MultiplicationOfConstants`, `MultiplicationOfCosAndTanNumber`, `MultiplicationOfEqualsElements(BinaryExpression, BinaryExpression, Expression)`, `MultiplicationOfEqualsElements(BinaryExpression, Expression, BinaryExpression)`, `MultiplicationOfEqualsElements(BinaryExpression, Expression, Expression)`, `MultiplicationOfTanAndCosNumber`, `MultiplicationWithNegate(BinaryExpression, Expression, UnaryExpression)`, `MultiplicationWithNegate(BinaryExpression, UnaryExpression, Expression)`, `MultiplicationWithZeroOrOne(BinaryExpression, ConstantExpression, Expression)`, `MultiplicationWithZeroOrOne(BinaryExpression, Expression, ConstantExpression)`, `NegateWithSubstraction`, `SubstractionOfConstants`, `SubstractionOfEqualsElements`, `SubstractionWithAddition`, `SubstractionWithNegate(BinaryExpression, Expression, UnaryExpression)`, `SubstractionWithNegate(BinaryExpression, UnaryExpression, Expression)`, `SubstractionWithSubstraction`, `SubstractionWithZero(BinaryExpression, ConstantExpression, Expression)`, `SubstractionWithZero(BinaryExpression, Expression, ConstantExpression)` |
| `SubstractionWithSubstraction` | `AdditionOfConstants`, `AdditionOfCos2andSin2Number`, `AdditionOfEqualsElements`, `AdditionWithNegate(BinaryExpression, Expression, UnaryExpression)`, `AdditionWithNegate(BinaryExpression, UnaryExpression, Expression)`, `AdditionWithZero(BinaryExpression, ConstantExpression, Expression)`, `AdditionWithZero(BinaryExpression, Expression, ConstantExpression)`, `Logarithm10SimplificationAddNumber`, `Logarithm10SimplificationSubstractNumber`, `LogarithmSimplificationAddNumber`, `LogarithmSimplificationSubstractNumber`, `Multiplication(BinaryExpression, BinaryExpression, BinaryExpression)`, `Multiplication(BinaryExpression, ConstantExpression, BinaryExpression)`, `Multiplication(BinaryExpression, Expression, ConstantExpression)`, `MultiplicationOfConstants`, `MultiplicationOfCosAndTanNumber`, `MultiplicationOfEqualsElements(BinaryExpression, BinaryExpression, Expression)`, `MultiplicationOfEqualsElements(BinaryExpression, Expression, BinaryExpression)`, `MultiplicationOfEqualsElements(BinaryExpression, Expression, Expression)`, `MultiplicationOfTanAndCosNumber`, `MultiplicationWithNegate(BinaryExpression, Expression, UnaryExpression)`, `MultiplicationWithNegate(BinaryExpression, UnaryExpression, Expression)`, `MultiplicationWithZeroOrOne(BinaryExpression, ConstantExpression, Expression)`, `MultiplicationWithZeroOrOne(BinaryExpression, Expression, ConstantExpression)`, `NegateWithSubstraction`, `SubstractionOfConstants`, `SubstractionOfEqualsElements`, `SubstractionWithAddition`, `SubstractionWithNegate(BinaryExpression, Expression, UnaryExpression)`, `SubstractionWithNegate(BinaryExpression, UnaryExpression, Expression)`, `SubstractionWithSubstraction`, `SubstractionWithZero(BinaryExpression, ConstantExpression, Expression)`, `SubstractionWithZero(BinaryExpression, Expression, ConstantExpression)` |
| `AdditionOfEqualsElements` |  |
| `SubstractionOfEqualsElements` |  |
| `Multiplication(BinaryExpression, Expression, ConstantExpression)` | `Multiplication(BinaryExpression, BinaryExpression, BinaryExpression)`, `Multiplication(BinaryExpression, ConstantExpression, BinaryExpression)`, `Multiplication(BinaryExpression, Expression, ConstantExpression)`, `MultiplicationOfConstants`, `MultiplicationOfCosAndTanNumber`, `MultiplicationOfEqualsElements(BinaryExpression, BinaryExpression, Expression)`, `MultiplicationOfEqualsElements(BinaryExpression, Expression, BinaryExpression)`, `MultiplicationOfEqualsElements(BinaryExpression, Expression, Expression)`, `MultiplicationOfTanAndCosNumber`, `MultiplicationWithNegate(BinaryExpression, Expression, UnaryExpression)`, `MultiplicationWithNegate(BinaryExpression, UnaryExpression, Expression)`, `MultiplicationWithZeroOrOne(BinaryExpression, ConstantExpression, Expression)`, `MultiplicationWithZeroOrOne(BinaryExpression, Expression, ConstantExpression)` |
| `Multiplication(BinaryExpression, ConstantExpression, BinaryExpression)` | `Multiplication(BinaryExpression, BinaryExpression, BinaryExpression)`, `Multiplication(BinaryExpression, ConstantExpression, BinaryExpression)`, `Multiplication(BinaryExpression, Expression, ConstantExpression)`, `MultiplicationOfConstants`, `MultiplicationOfCosAndTanNumber`, `MultiplicationOfEqualsElements(BinaryExpression, BinaryExpression, Expression)`, `MultiplicationOfEqualsElements(BinaryExpression, Expression, BinaryExpression)`, `MultiplicationOfEqualsElements(BinaryExpression, Expression, Expression)`, `MultiplicationOfTanAndCosNumber`, `MultiplicationWithNegate(BinaryExpression, Expression, UnaryExpression)`, `MultiplicationWithNegate(BinaryExpression, UnaryExpression, Expression)`, `MultiplicationWithZeroOrOne(BinaryExpression, ConstantExpression, Expression)`, `MultiplicationWithZeroOrOne(BinaryExpression, Expression, ConstantExpression)` |
| `Multiplication(BinaryExpression, BinaryExpression, BinaryExpression)` | `Multiplication(BinaryExpression, BinaryExpression, BinaryExpression)`, `Multiplication(BinaryExpression, ConstantExpression, BinaryExpression)`, `Multiplication(BinaryExpression, Expression, ConstantExpression)`, `MultiplicationOfConstants`, `MultiplicationOfCosAndTanNumber`, `MultiplicationOfEqualsElements(BinaryExpression, BinaryExpression, Expression)`, `MultiplicationOfEqualsElements(BinaryExpression, Expression, BinaryExpression)`, `MultiplicationOfEqualsElements(BinaryExpression, Expression, Expression)`, `MultiplicationOfTanAndCosNumber`, `MultiplicationWithNegate(BinaryExpression, Expression, UnaryExpression)`, `MultiplicationWithNegate(BinaryExpression, UnaryExpression, Expression)`, `MultiplicationWithZeroOrOne(BinaryExpression, ConstantExpression, Expression)`, `MultiplicationWithZeroOrOne(BinaryExpression, Expression, ConstantExpression)` |
| `MultiplicationWithNegate(BinaryExpression, Expression, UnaryExpression)` | `AdditionOfConstants`, `AdditionOfCos2andSin2Number`, `AdditionOfEqualsElements`, `AdditionWithNegate(BinaryExpression, Expression, UnaryExpression)`, `AdditionWithNegate(BinaryExpression, UnaryExpression, Expression)`, `AdditionWithZero(BinaryExpression, ConstantExpression, Expression)`, `AdditionWithZero(BinaryExpression, Expression, ConstantExpression)`, `Logarithm10SimplificationAddNumber`, `Logarithm10SimplificationSubstractNumber`, `LogarithmSimplificationAddNumber`, `LogarithmSimplificationSubstractNumber`, `Multiplication(BinaryExpression, BinaryExpression, BinaryExpression)`, `Multiplication(BinaryExpression, ConstantExpression, BinaryExpression)`, `Multiplication(BinaryExpression, Expression, ConstantExpression)`, `MultiplicationOfConstants`, `MultiplicationOfCosAndTanNumber`, `MultiplicationOfEqualsElements(BinaryExpression, BinaryExpression, Expression)`, `MultiplicationOfEqualsElements(BinaryExpression, Expression, BinaryExpression)`, `MultiplicationOfEqualsElements(BinaryExpression, Expression, Expression)`, `MultiplicationOfTanAndCosNumber`, `MultiplicationWithNegate(BinaryExpression, Expression, UnaryExpression)`, `MultiplicationWithNegate(BinaryExpression, UnaryExpression, Expression)`, `MultiplicationWithZeroOrOne(BinaryExpression, ConstantExpression, Expression)`, `MultiplicationWithZeroOrOne(BinaryExpression, Expression, ConstantExpression)`, `NegateWithSubstraction`, `SubstractionOfConstants`, `SubstractionOfEqualsElements`, `SubstractionWithAddition`, `SubstractionWithNegate(BinaryExpression, Expression, UnaryExpression)`, `SubstractionWithNegate(BinaryExpression, UnaryExpression, Expression)`, `SubstractionWithSubstraction`, `SubstractionWithZero(BinaryExpression, ConstantExpression, Expression)`, `SubstractionWithZero(BinaryExpression, Expression, ConstantExpression)` |
| `MultiplicationWithNegate(BinaryExpression, UnaryExpression, Expression)` | `AdditionOfConstants`, `AdditionOfCos2andSin2Number`, `AdditionOfEqualsElements`, `AdditionWithNegate(BinaryExpression, Expression, UnaryExpression)`, `AdditionWithNegate(BinaryExpression, UnaryExpression, Expression)`, `AdditionWithZero(BinaryExpression, ConstantExpression, Expression)`, `AdditionWithZero(BinaryExpression, Expression, ConstantExpression)`, `Logarithm10SimplificationAddNumber`, `Logarithm10SimplificationSubstractNumber`, `LogarithmSimplificationAddNumber`, `LogarithmSimplificationSubstractNumber`, `Multiplication(BinaryExpression, BinaryExpression, BinaryExpression)`, `Multiplication(BinaryExpression, ConstantExpression, BinaryExpression)`, `Multiplication(BinaryExpression, Expression, ConstantExpression)`, `MultiplicationOfConstants`, `MultiplicationOfCosAndTanNumber`, `MultiplicationOfEqualsElements(BinaryExpression, BinaryExpression, Expression)`, `MultiplicationOfEqualsElements(BinaryExpression, Expression, BinaryExpression)`, `MultiplicationOfEqualsElements(BinaryExpression, Expression, Expression)`, `MultiplicationOfTanAndCosNumber`, `MultiplicationWithNegate(BinaryExpression, Expression, UnaryExpression)`, `MultiplicationWithNegate(BinaryExpression, UnaryExpression, Expression)`, `MultiplicationWithZeroOrOne(BinaryExpression, ConstantExpression, Expression)`, `MultiplicationWithZeroOrOne(BinaryExpression, Expression, ConstantExpression)`, `NegateWithSubstraction`, `SubstractionOfConstants`, `SubstractionOfEqualsElements`, `SubstractionWithAddition`, `SubstractionWithNegate(BinaryExpression, Expression, UnaryExpression)`, `SubstractionWithNegate(BinaryExpression, UnaryExpression, Expression)`, `SubstractionWithSubstraction`, `SubstractionWithZero(BinaryExpression, ConstantExpression, Expression)`, `SubstractionWithZero(BinaryExpression, Expression, ConstantExpression)` |
| `DivisionWithNegate(BinaryExpression, Expression, UnaryExpression)` | `AdditionOfConstants`, `AdditionOfCos2andSin2Number`, `AdditionOfEqualsElements`, `AdditionWithNegate(BinaryExpression, Expression, UnaryExpression)`, `AdditionWithNegate(BinaryExpression, UnaryExpression, Expression)`, `AdditionWithZero(BinaryExpression, ConstantExpression, Expression)`, `AdditionWithZero(BinaryExpression, Expression, ConstantExpression)`, `DivideWithZero`, `DivideWithZeroOrOne`, `DivisionOfConstants`, `DivisionOfCosAndSinNumber`, `DivisionOfDivision(BinaryExpression, BinaryExpression, BinaryExpression)`, `DivisionOfDivision(BinaryExpression, BinaryExpression, Expression)`, `DivisionOfDivision(BinaryExpression, Expression, BinaryExpression)`, `DivisionOfSinAndCosNumber`, `DivisionOfSinAndTanNumber`, `DivisionWithNegate(BinaryExpression, Expression, UnaryExpression)`, `DivisionWithNegate(BinaryExpression, UnaryExpression, Expression)`, `Logarithm10SimplificationAddNumber`, `Logarithm10SimplificationSubstractNumber`, `LogarithmSimplificationAddNumber`, `LogarithmSimplificationSubstractNumber`, `Multiplication(BinaryExpression, BinaryExpression, BinaryExpression)`, `Multiplication(BinaryExpression, ConstantExpression, BinaryExpression)`, `Multiplication(BinaryExpression, Expression, ConstantExpression)`, `MultiplicationOfConstants`, `MultiplicationOfCosAndTanNumber`, `MultiplicationOfEqualsElements(BinaryExpression, BinaryExpression, Expression)`, `MultiplicationOfEqualsElements(BinaryExpression, Expression, BinaryExpression)`, `MultiplicationOfEqualsElements(BinaryExpression, Expression, Expression)`, `MultiplicationOfTanAndCosNumber`, `MultiplicationWithNegate(BinaryExpression, Expression, UnaryExpression)`, `MultiplicationWithNegate(BinaryExpression, UnaryExpression, Expression)`, `MultiplicationWithZeroOrOne(BinaryExpression, ConstantExpression, Expression)`, `MultiplicationWithZeroOrOne(BinaryExpression, Expression, ConstantExpression)`, `NegateWithSubstraction`, `SubstractionOfConstants`, `SubstractionOfEqualsElements`, `SubstractionWithAddition`, `SubstractionWithNegate(BinaryExpression, Expression, UnaryExpression)`, `SubstractionWithNegate(BinaryExpression, UnaryExpression, Expression)`, `SubstractionWithSubstraction`, `SubstractionWithZero(BinaryExpression, ConstantExpression, Expression)`, `SubstractionWithZero(BinaryExpression, Expression, ConstantExpression)` |
| `DivisionWithNegate(BinaryExpression, UnaryExpression, Expression)` | `AdditionOfConstants`, `AdditionOfCos2andSin2Number`, `AdditionOfEqualsElements`, `AdditionWithNegate(BinaryExpression, Expression, UnaryExpression)`, `AdditionWithNegate(BinaryExpression, UnaryExpression, Expression)`, `AdditionWithZero(BinaryExpression, ConstantExpression, Expression)`, `AdditionWithZero(BinaryExpression, Expression, ConstantExpression)`, `DivideWithZero`, `DivideWithZeroOrOne`, `DivisionOfConstants`, `DivisionOfCosAndSinNumber`, `DivisionOfDivision(BinaryExpression, BinaryExpression, BinaryExpression)`, `DivisionOfDivision(BinaryExpression, BinaryExpression, Expression)`, `DivisionOfDivision(BinaryExpression, Expression, BinaryExpression)`, `DivisionOfSinAndCosNumber`, `DivisionOfSinAndTanNumber`, `DivisionWithNegate(BinaryExpression, Expression, UnaryExpression)`, `DivisionWithNegate(BinaryExpression, UnaryExpression, Expression)`, `Logarithm10SimplificationAddNumber`, `Logarithm10SimplificationSubstractNumber`, `LogarithmSimplificationAddNumber`, `LogarithmSimplificationSubstractNumber`, `Multiplication(BinaryExpression, BinaryExpression, BinaryExpression)`, `Multiplication(BinaryExpression, ConstantExpression, BinaryExpression)`, `Multiplication(BinaryExpression, Expression, ConstantExpression)`, `MultiplicationOfConstants`, `MultiplicationOfCosAndTanNumber`, `MultiplicationOfEqualsElements(BinaryExpression, BinaryExpression, Expression)`, `MultiplicationOfEqualsElements(BinaryExpression, Expression, BinaryExpression)`, `MultiplicationOfEqualsElements(BinaryExpression, Expression, Expression)`, `MultiplicationOfTanAndCosNumber`, `MultiplicationWithNegate(BinaryExpression, Expression, UnaryExpression)`, `MultiplicationWithNegate(BinaryExpression, UnaryExpression, Expression)`, `MultiplicationWithZeroOrOne(BinaryExpression, ConstantExpression, Expression)`, `MultiplicationWithZeroOrOne(BinaryExpression, Expression, ConstantExpression)`, `NegateWithSubstraction`, `SubstractionOfConstants`, `SubstractionOfEqualsElements`, `SubstractionWithAddition`, `SubstractionWithNegate(BinaryExpression, Expression, UnaryExpression)`, `SubstractionWithNegate(BinaryExpression, UnaryExpression, Expression)`, `SubstractionWithSubstraction`, `SubstractionWithZero(BinaryExpression, ConstantExpression, Expression)`, `SubstractionWithZero(BinaryExpression, Expression, ConstantExpression)` |
| `MultiplicationOfEqualsElements(BinaryExpression, BinaryExpression, Expression)` | `Multiplication(BinaryExpression, BinaryExpression, BinaryExpression)`, `Multiplication(BinaryExpression, ConstantExpression, BinaryExpression)`, `Multiplication(BinaryExpression, Expression, ConstantExpression)`, `MultiplicationOfConstants`, `MultiplicationOfCosAndTanNumber`, `MultiplicationOfEqualsElements(BinaryExpression, BinaryExpression, Expression)`, `MultiplicationOfEqualsElements(BinaryExpression, Expression, BinaryExpression)`, `MultiplicationOfEqualsElements(BinaryExpression, Expression, Expression)`, `MultiplicationOfTanAndCosNumber`, `MultiplicationWithNegate(BinaryExpression, Expression, UnaryExpression)`, `MultiplicationWithNegate(BinaryExpression, UnaryExpression, Expression)`, `MultiplicationWithZeroOrOne(BinaryExpression, ConstantExpression, Expression)`, `MultiplicationWithZeroOrOne(BinaryExpression, Expression, ConstantExpression)` |
| `MultiplicationOfEqualsElements(BinaryExpression, Expression, BinaryExpression)` | `Multiplication(BinaryExpression, BinaryExpression, BinaryExpression)`, `Multiplication(BinaryExpression, ConstantExpression, BinaryExpression)`, `Multiplication(BinaryExpression, Expression, ConstantExpression)`, `MultiplicationOfConstants`, `MultiplicationOfCosAndTanNumber`, `MultiplicationOfEqualsElements(BinaryExpression, BinaryExpression, Expression)`, `MultiplicationOfEqualsElements(BinaryExpression, Expression, BinaryExpression)`, `MultiplicationOfEqualsElements(BinaryExpression, Expression, Expression)`, `MultiplicationOfTanAndCosNumber`, `MultiplicationWithNegate(BinaryExpression, Expression, UnaryExpression)`, `MultiplicationWithNegate(BinaryExpression, UnaryExpression, Expression)`, `MultiplicationWithZeroOrOne(BinaryExpression, ConstantExpression, Expression)`, `MultiplicationWithZeroOrOne(BinaryExpression, Expression, ConstantExpression)` |
| `MultiplicationOfEqualsElements(BinaryExpression, Expression, Expression)` | `AdditionOfConstants`, `AdditionOfCos2andSin2Number`, `AdditionOfEqualsElements`, `AdditionWithNegate(BinaryExpression, Expression, UnaryExpression)`, `AdditionWithNegate(BinaryExpression, UnaryExpression, Expression)`, `AdditionWithZero(BinaryExpression, ConstantExpression, Expression)`, `AdditionWithZero(BinaryExpression, Expression, ConstantExpression)`, `Logarithm10SimplificationAddNumber`, `LogarithmSimplificationAddNumber`, `PowerByZeroOrOne`, `PowerOfConstants`, `PowerOfZeroOrOne` |
| `DivisionOfDivision(BinaryExpression, BinaryExpression, BinaryExpression)` | `DivideWithZero`, `DivideWithZeroOrOne`, `DivisionOfConstants`, `DivisionOfCosAndSinNumber`, `DivisionOfDivision(BinaryExpression, BinaryExpression, BinaryExpression)`, `DivisionOfDivision(BinaryExpression, BinaryExpression, Expression)`, `DivisionOfDivision(BinaryExpression, Expression, BinaryExpression)`, `DivisionOfSinAndCosNumber`, `DivisionOfSinAndTanNumber`, `DivisionWithNegate(BinaryExpression, Expression, UnaryExpression)`, `DivisionWithNegate(BinaryExpression, UnaryExpression, Expression)`, `Multiplication(BinaryExpression, BinaryExpression, BinaryExpression)`, `Multiplication(BinaryExpression, ConstantExpression, BinaryExpression)`, `Multiplication(BinaryExpression, Expression, ConstantExpression)`, `MultiplicationOfConstants`, `MultiplicationOfCosAndTanNumber`, `MultiplicationOfEqualsElements(BinaryExpression, BinaryExpression, Expression)`, `MultiplicationOfEqualsElements(BinaryExpression, Expression, BinaryExpression)`, `MultiplicationOfEqualsElements(BinaryExpression, Expression, Expression)`, `MultiplicationOfTanAndCosNumber`, `MultiplicationWithNegate(BinaryExpression, Expression, UnaryExpression)`, `MultiplicationWithNegate(BinaryExpression, UnaryExpression, Expression)`, `MultiplicationWithZeroOrOne(BinaryExpression, ConstantExpression, Expression)`, `MultiplicationWithZeroOrOne(BinaryExpression, Expression, ConstantExpression)` |
| `DivisionOfDivision(BinaryExpression, Expression, BinaryExpression)` | `DivideWithZero`, `DivideWithZeroOrOne`, `DivisionOfConstants`, `DivisionOfCosAndSinNumber`, `DivisionOfDivision(BinaryExpression, BinaryExpression, BinaryExpression)`, `DivisionOfDivision(BinaryExpression, BinaryExpression, Expression)`, `DivisionOfDivision(BinaryExpression, Expression, BinaryExpression)`, `DivisionOfSinAndCosNumber`, `DivisionOfSinAndTanNumber`, `DivisionWithNegate(BinaryExpression, Expression, UnaryExpression)`, `DivisionWithNegate(BinaryExpression, UnaryExpression, Expression)`, `Multiplication(BinaryExpression, BinaryExpression, BinaryExpression)`, `Multiplication(BinaryExpression, ConstantExpression, BinaryExpression)`, `Multiplication(BinaryExpression, Expression, ConstantExpression)`, `MultiplicationOfConstants`, `MultiplicationOfCosAndTanNumber`, `MultiplicationOfEqualsElements(BinaryExpression, BinaryExpression, Expression)`, `MultiplicationOfEqualsElements(BinaryExpression, Expression, BinaryExpression)`, `MultiplicationOfEqualsElements(BinaryExpression, Expression, Expression)`, `MultiplicationOfTanAndCosNumber`, `MultiplicationWithNegate(BinaryExpression, Expression, UnaryExpression)`, `MultiplicationWithNegate(BinaryExpression, UnaryExpression, Expression)`, `MultiplicationWithZeroOrOne(BinaryExpression, ConstantExpression, Expression)`, `MultiplicationWithZeroOrOne(BinaryExpression, Expression, ConstantExpression)` |
| `DivisionOfDivision(BinaryExpression, BinaryExpression, Expression)` | `DivideWithZero`, `DivideWithZeroOrOne`, `DivisionOfConstants`, `DivisionOfCosAndSinNumber`, `DivisionOfDivision(BinaryExpression, BinaryExpression, BinaryExpression)`, `DivisionOfDivision(BinaryExpression, BinaryExpression, Expression)`, `DivisionOfDivision(BinaryExpression, Expression, BinaryExpression)`, `DivisionOfSinAndCosNumber`, `DivisionOfSinAndTanNumber`, `DivisionWithNegate(BinaryExpression, Expression, UnaryExpression)`, `DivisionWithNegate(BinaryExpression, UnaryExpression, Expression)`, `Multiplication(BinaryExpression, BinaryExpression, BinaryExpression)`, `Multiplication(BinaryExpression, ConstantExpression, BinaryExpression)`, `Multiplication(BinaryExpression, Expression, ConstantExpression)`, `MultiplicationOfConstants`, `MultiplicationOfCosAndTanNumber`, `MultiplicationOfEqualsElements(BinaryExpression, BinaryExpression, Expression)`, `MultiplicationOfEqualsElements(BinaryExpression, Expression, BinaryExpression)`, `MultiplicationOfEqualsElements(BinaryExpression, Expression, Expression)`, `MultiplicationOfTanAndCosNumber`, `MultiplicationWithNegate(BinaryExpression, Expression, UnaryExpression)`, `MultiplicationWithNegate(BinaryExpression, UnaryExpression, Expression)`, `MultiplicationWithZeroOrOne(BinaryExpression, ConstantExpression, Expression)`, `MultiplicationWithZeroOrOne(BinaryExpression, Expression, ConstantExpression)` |
| `PowerConvertionNumber1` | `PowerByZeroOrOne`, `PowerOfConstants`, `PowerOfZeroOrOne` |
| `PowerConvertionNumber2` | `PowerByZeroOrOne`, `PowerOfConstants`, `PowerOfZeroOrOne` |
| `LogarithmSimplificationAddNumber` | `ACosConversionMath`, `ACoshConversionMath`, `ASinConversionMath`, `ASinhConversionMath`, `ATanConversionMath`, `ATanhConversionMath`, `AbsConversionMath`, `CbrtConversionMath`, `CeilingConversionMath`, `ClampConversionMath`, `CosConversionMath`, `CoshConversionMath`, `FloorConversionMath`, `Log10ConversionMath`, `Log2ConversionMath`, `LogConversionMath`, `MaxConversionMath`, `MinConversionMath`, `Multiplication(BinaryExpression, BinaryExpression, BinaryExpression)`, `Multiplication(BinaryExpression, ConstantExpression, BinaryExpression)`, `Multiplication(BinaryExpression, Expression, ConstantExpression)`, `MultiplicationOfConstants`, `MultiplicationOfCosAndTanNumber`, `MultiplicationOfEqualsElements(BinaryExpression, BinaryExpression, Expression)`, `MultiplicationOfEqualsElements(BinaryExpression, Expression, BinaryExpression)`, `MultiplicationOfEqualsElements(BinaryExpression, Expression, Expression)`, `MultiplicationOfTanAndCosNumber`, `MultiplicationWithNegate(BinaryExpression, Expression, UnaryExpression)`, `MultiplicationWithNegate(BinaryExpression, UnaryExpression, Expression)`, `MultiplicationWithZeroOrOne(BinaryExpression, ConstantExpression, Expression)`, `MultiplicationWithZeroOrOne(BinaryExpression, Expression, ConstantExpression)`, `PowerConversionMath`, `PowerConvertionNumber1`, `PowerConvertionNumber2`, `RoundConversionMath`, `SignConversionMath`, `SinConversionMath`, `SinhConversionMath`, `SqrtConversionMath`, `TanConversionMath`, `TanhConversionMath` |
| `LogarithmSimplificationSubstractNumber` | `ACosConversionMath`, `ACoshConversionMath`, `ASinConversionMath`, `ASinhConversionMath`, `ATanConversionMath`, `ATanhConversionMath`, `AbsConversionMath`, `CbrtConversionMath`, `CeilingConversionMath`, `ClampConversionMath`, `CosConversionMath`, `CoshConversionMath`, `DivideWithZero`, `DivideWithZeroOrOne`, `DivisionOfConstants`, `DivisionOfCosAndSinNumber`, `DivisionOfDivision(BinaryExpression, BinaryExpression, BinaryExpression)`, `DivisionOfDivision(BinaryExpression, BinaryExpression, Expression)`, `DivisionOfDivision(BinaryExpression, Expression, BinaryExpression)`, `DivisionOfSinAndCosNumber`, `DivisionOfSinAndTanNumber`, `DivisionWithNegate(BinaryExpression, Expression, UnaryExpression)`, `DivisionWithNegate(BinaryExpression, UnaryExpression, Expression)`, `FloorConversionMath`, `Log10ConversionMath`, `Log2ConversionMath`, `LogConversionMath`, `MaxConversionMath`, `MinConversionMath`, `PowerConversionMath`, `PowerConvertionNumber1`, `PowerConvertionNumber2`, `RoundConversionMath`, `SignConversionMath`, `SinConversionMath`, `SinhConversionMath`, `SqrtConversionMath`, `TanConversionMath`, `TanhConversionMath` |
| `Logarithm10SimplificationAddNumber` | `ACosConversionMath`, `ACoshConversionMath`, `ASinConversionMath`, `ASinhConversionMath`, `ATanConversionMath`, `ATanhConversionMath`, `AbsConversionMath`, `CbrtConversionMath`, `CeilingConversionMath`, `ClampConversionMath`, `CosConversionMath`, `CoshConversionMath`, `FloorConversionMath`, `Log10ConversionMath`, `Log2ConversionMath`, `LogConversionMath`, `MaxConversionMath`, `MinConversionMath`, `Multiplication(BinaryExpression, BinaryExpression, BinaryExpression)`, `Multiplication(BinaryExpression, ConstantExpression, BinaryExpression)`, `Multiplication(BinaryExpression, Expression, ConstantExpression)`, `MultiplicationOfConstants`, `MultiplicationOfCosAndTanNumber`, `MultiplicationOfEqualsElements(BinaryExpression, BinaryExpression, Expression)`, `MultiplicationOfEqualsElements(BinaryExpression, Expression, BinaryExpression)`, `MultiplicationOfEqualsElements(BinaryExpression, Expression, Expression)`, `MultiplicationOfTanAndCosNumber`, `MultiplicationWithNegate(BinaryExpression, Expression, UnaryExpression)`, `MultiplicationWithNegate(BinaryExpression, UnaryExpression, Expression)`, `MultiplicationWithZeroOrOne(BinaryExpression, ConstantExpression, Expression)`, `MultiplicationWithZeroOrOne(BinaryExpression, Expression, ConstantExpression)`, `PowerConversionMath`, `PowerConvertionNumber1`, `PowerConvertionNumber2`, `RoundConversionMath`, `SignConversionMath`, `SinConversionMath`, `SinhConversionMath`, `SqrtConversionMath`, `TanConversionMath`, `TanhConversionMath` |
| `Logarithm10SimplificationSubstractNumber` | `ACosConversionMath`, `ACoshConversionMath`, `ASinConversionMath`, `ASinhConversionMath`, `ATanConversionMath`, `ATanhConversionMath`, `AbsConversionMath`, `CbrtConversionMath`, `CeilingConversionMath`, `ClampConversionMath`, `CosConversionMath`, `CoshConversionMath`, `DivideWithZero`, `DivideWithZeroOrOne`, `DivisionOfConstants`, `DivisionOfCosAndSinNumber`, `DivisionOfDivision(BinaryExpression, BinaryExpression, BinaryExpression)`, `DivisionOfDivision(BinaryExpression, BinaryExpression, Expression)`, `DivisionOfDivision(BinaryExpression, Expression, BinaryExpression)`, `DivisionOfSinAndCosNumber`, `DivisionOfSinAndTanNumber`, `DivisionWithNegate(BinaryExpression, Expression, UnaryExpression)`, `DivisionWithNegate(BinaryExpression, UnaryExpression, Expression)`, `FloorConversionMath`, `Log10ConversionMath`, `Log2ConversionMath`, `LogConversionMath`, `MaxConversionMath`, `MinConversionMath`, `PowerConversionMath`, `PowerConvertionNumber1`, `PowerConvertionNumber2`, `RoundConversionMath`, `SignConversionMath`, `SinConversionMath`, `SinhConversionMath`, `SqrtConversionMath`, `TanConversionMath`, `TanhConversionMath` |
| `AdditionOfCos2andSin2Number` |  |
| `DivisionOfCosAndSinNumber` |  |
| `DivisionOfSinAndCosNumber` |  |
| `MultiplicationOfCosAndTanNumber` |  |
| `MultiplicationOfTanAndCosNumber` |  |
| `DivisionOfSinAndTanNumber` |  |
| `PowerConversionMath` | `PowerByZeroOrOne`, `PowerOfConstants`, `PowerOfZeroOrOne` |

## Dynamic graph (observed by the termination campaign)

`via`: B applied inside a treatment A requested. `consumed`: B applied to the parent of a node A rewrote (a correlation, not a proof).

| Kind | A | B | Occurrences |
|---|---|---|---:|
| consumed | `SubstractionOfConstants` | `SubstractionOfConstants` | 14588 |
| consumed | `DivisionOfConstants` | `DivisionOfConstants` | 6535 |
| consumed | `PowerOfConstants` | `AdditionOfConstants` | 5992 |
| via | `FlattenAdditiveChain` | `MultiplicationOfConstants` | 2201 |
| consumed | `MultiplicationOfConstants` | `FlattenAdditiveChain` | 2192 |
| via | `SubstractionOfEqualsElements` | `FlattenAdditiveChain` | 2010 |
| via | `MultiplicationOfEqualsElements(BinaryExpression, Expression, Expression)` | `FlattenAdditiveChain` | 1895 |
| consumed | `DivisionOfConstants` | `DivisionOfDivision(BinaryExpression, Expression, BinaryExpression)` | 1834 |
| consumed | `DivisionOfConstants` | `DivisionOfDivision(BinaryExpression, BinaryExpression, Expression)` | 1393 |
| consumed | `Multiplication(BinaryExpression, Expression, ConstantExpression)` | `DivisionOfDivision(BinaryExpression, BinaryExpression, Expression)` | 1106 |
| via | `DivisionOfDivision(BinaryExpression, BinaryExpression, Expression)` | `Multiplication(BinaryExpression, Expression, ConstantExpression)` | 1105 |
| via | `MultiplicationOfEqualsElements(BinaryExpression, Expression, Expression)` | `AdditionOfConstants` | 1056 |
| consumed | `AdditionOfConstants` | `MultiplicationOfEqualsElements(BinaryExpression, Expression, Expression)` | 1056 |
| consumed | `SubstractionOfConstants` | `SubstractionWithAddition` | 1012 |
| via | `SubstractionWithAddition` | `SubstractionOfConstants` | 968 |
| consumed | `SubstractionOfConstants` | `MultiplicationOfConstants` | 899 |
| consumed | `AdditionOfConstants` | `SubstractionOfConstants` | 824 |
| consumed | `MultiplicationOfConstants` | `MultiplicationOfConstants` | 806 |
| consumed | `DivisionOfConstants` | `MultiplicationOfConstants` | 798 |
| consumed | `PowerOfConstants` | `PowerOfConstants` | 771 |
| consumed | `PowerOfZeroOrOne` | `AdditionOfConstants` | 760 |
| consumed | `LogConversionMath` | `LogarithmSimplificationAddNumber` | 744 |
| consumed | `LogConversionMath` | `LogarithmSimplificationSubstractNumber` | 692 |
| via | `DivisionOfDivision(BinaryExpression, BinaryExpression, BinaryExpression)` | `Multiplication(BinaryExpression, Expression, ConstantExpression)` | 654 |
| consumed | `Multiplication(BinaryExpression, Expression, ConstantExpression)` | `DivisionOfDivision(BinaryExpression, BinaryExpression, BinaryExpression)` | 654 |
| consumed | `MultiplicationOfConstants` | `DivisionOfDivision(BinaryExpression, Expression, BinaryExpression)` | 651 |
| via | `DivisionOfDivision(BinaryExpression, Expression, BinaryExpression)` | `MultiplicationOfConstants` | 649 |
| consumed | `DivideWithZeroOrOne` | `DivisionOfDivision(BinaryExpression, Expression, BinaryExpression)` | 629 |
| consumed | `DivisionOfConstants` | `DivideWithZeroOrOne` | 590 |
| via | `FlattenAdditiveChain` | `PowerByZeroOrOne` | 575 |
| consumed | `PowerByZeroOrOne` | `FlattenAdditiveChain` | 575 |
| via | `FlattenAdditiveChain` | `Multiplication(BinaryExpression, Expression, ConstantExpression)` | 555 |
| consumed | `Multiplication(BinaryExpression, Expression, ConstantExpression)` | `FlattenAdditiveChain` | 548 |
| consumed | `FlattenAdditiveChain` | `MultiplicationWithZeroOrOne(BinaryExpression, ConstantExpression, Expression)` | 533 |
| via | `DivisionOfDivision(BinaryExpression, Expression, BinaryExpression)` | `DivideWithZeroOrOne` | 495 |
| consumed | `MultiplicationOfConstants` | `DivisionOfDivision(BinaryExpression, BinaryExpression, Expression)` | 495 |
| via | `DivisionOfDivision(BinaryExpression, BinaryExpression, Expression)` | `MultiplicationOfConstants` | 494 |
| via | `DivisionOfDivision(BinaryExpression, BinaryExpression, BinaryExpression)` | `MultiplicationOfConstants` | 488 |
| consumed | `MultiplicationOfConstants` | `DivisionOfDivision(BinaryExpression, BinaryExpression, BinaryExpression)` | 488 |
| via | `AdditionOfEqualsElements` | `FlattenAdditiveChain` | 485 |
| via | `DivisionOfDivision(BinaryExpression, BinaryExpression, BinaryExpression)` | `MultiplicationOfEqualsElements(BinaryExpression, Expression, Expression)` | 426 |
| consumed | `MultiplicationOfEqualsElements(BinaryExpression, Expression, Expression)` | `DivisionOfDivision(BinaryExpression, BinaryExpression, BinaryExpression)` | 426 |
| consumed | `MultiplicationWithZeroOrOne(BinaryExpression, ConstantExpression, Expression)` | `DivisionOfDivision(BinaryExpression, Expression, BinaryExpression)` | 424 |
| consumed | `MultiplicationOfConstants` | `DivisionOfConstants` | 424 |
| via | `DivisionOfDivision(BinaryExpression, Expression, BinaryExpression)` | `MultiplicationWithZeroOrOne(BinaryExpression, ConstantExpression, Expression)` | 422 |
| consumed | `AdditionOfConstants` | `MultiplicationOfConstants` | 419 |
| consumed | `SubstractionOfConstants` | `AdditionOfConstants` | 414 |
| via | `AdditionOfEqualsElements` | `LogConversionMath` | 408 |
| via | `FlattenAdditiveChain` | `MultiplicationWithZeroOrOne(BinaryExpression, Expression, ConstantExpression)` | 406 |
| consumed | `MultiplicationWithZeroOrOne(BinaryExpression, Expression, ConstantExpression)` | `FlattenAdditiveChain` | 401 |
| consumed | `DivideWithZero` | `DivisionOfConstants` | 400 |
| via | `FlattenAdditiveChain` | `MultiplicationWithZeroOrOne(BinaryExpression, ConstantExpression, Expression)` | 397 |
| consumed | `MultiplicationWithZeroOrOne(BinaryExpression, ConstantExpression, Expression)` | `FlattenAdditiveChain` | 393 |
| consumed | `SubstractionOfConstants` | `SubstractionWithZero(BinaryExpression, Expression, ConstantExpression)` | 386 |
| via | `SubstractionOfEqualsElements` | `LogConversionMath` | 375 |
| consumed | `SubstractionOfConstants` | `SubstractionWithZero(BinaryExpression, ConstantExpression, Expression)` | 372 |
| consumed | `PowerByZeroOrOne` | `AdditionOfConstants` | 359 |
| consumed | `DivideWithZeroOrOne` | `DivisionWithNegate(BinaryExpression, Expression, UnaryExpression)` | 356 |
| consumed | `DivisionOfConstants` | `DivideWithZero` | 350 |
| consumed | `DivideWithZeroOrOne` | `DivisionWithNegate(BinaryExpression, UnaryExpression, Expression)` | 329 |
| consumed | `PowerOfConstants` | `AdditionWithZero(BinaryExpression, Expression, ConstantExpression)` | 281 |
| consumed | `PowerOfConstants` | `AdditionWithZero(BinaryExpression, ConstantExpression, Expression)` | 280 |
| consumed | `SubstractionOfConstants` | `Multiplication(BinaryExpression, Expression, ConstantExpression)` | 277 |
| via | `SubstractionWithNegate(BinaryExpression, UnaryExpression, Expression)` | `FlattenAdditiveChain` | 239 |
| via | `SubstractionWithAddition` | `SubstractionWithSubstraction` | 232 |
| consumed | `SubstractionWithSubstraction` | `SubstractionWithAddition` | 232 |
| via | `SubstractionWithSubstraction` | `SubstractionWithZero(BinaryExpression, Expression, ConstantExpression)` | 229 |
| consumed | `SubstractionWithZero(BinaryExpression, Expression, ConstantExpression)` | `SubstractionWithSubstraction` | 229 |
| consumed | `DivideWithZeroOrOne` | `DivisionOfDivision(BinaryExpression, BinaryExpression, Expression)` | 223 |
| consumed | `SubstractionWithAddition` | `SubstractionWithAddition` | 216 |
| consumed | `SubstractionWithZero(BinaryExpression, ConstantExpression, Expression)` | `SubstractionWithNegate(BinaryExpression, UnaryExpression, Expression)` | 210 |
| consumed | `FlattenAdditiveChain` | `SubstractionWithAddition` | 189 |
| via | `DivisionOfDivision(BinaryExpression, BinaryExpression, BinaryExpression)` | `MultiplicationWithZeroOrOne(BinaryExpression, Expression, ConstantExpression)` | 187 |
| consumed | `MultiplicationWithZeroOrOne(BinaryExpression, Expression, ConstantExpression)` | `DivisionOfDivision(BinaryExpression, BinaryExpression, BinaryExpression)` | 187 |
| via | `DivisionOfDivision(BinaryExpression, BinaryExpression, BinaryExpression)` | `MultiplicationWithZeroOrOne(BinaryExpression, ConstantExpression, Expression)` | 187 |
| consumed | `MultiplicationWithZeroOrOne(BinaryExpression, ConstantExpression, Expression)` | `DivisionOfDivision(BinaryExpression, BinaryExpression, BinaryExpression)` | 187 |
| via | `SubstractionWithZero(BinaryExpression, ConstantExpression, Expression)` | `FlattenAdditiveChain` | 187 |
| consumed | `Multiplication(BinaryExpression, Expression, ConstantExpression)` | `DivisionOfDivision(BinaryExpression, Expression, BinaryExpression)` | 185 |
| via | `DivisionOfDivision(BinaryExpression, Expression, BinaryExpression)` | `Multiplication(BinaryExpression, Expression, ConstantExpression)` | 182 |
| consumed | `DivideWithZero` | `DivideWithZero` | 181 |
| consumed | `SubstractionWithZero(BinaryExpression, ConstantExpression, Expression)` | `AdditionWithNegate(BinaryExpression, Expression, UnaryExpression)` | 174 |
| consumed | `SubstractionOfConstants` | `DivisionOfConstants` | 164 |
| consumed | `PowerOfConstants` | `PowerOfZeroOrOne` | 159 |
| via | `DivisionOfDivision(BinaryExpression, Expression, BinaryExpression)` | `FlattenAdditiveChain` | 149 |
| consumed | `PowerOfZeroOrOne` | `AdditionWithZero(BinaryExpression, ConstantExpression, Expression)` | 145 |
| consumed | `MultiplicationOfConstants` | `AdditionOfConstants` | 143 |
| consumed | `DivisionOfDivision(BinaryExpression, Expression, BinaryExpression)` | `DivisionWithNegate(BinaryExpression, UnaryExpression, Expression)` | 141 |
| consumed | `AdditionOfConstants` | `Multiplication(BinaryExpression, Expression, ConstantExpression)` | 138 |
| consumed | `DivisionOfDivision(BinaryExpression, BinaryExpression, Expression)` | `DivisionWithNegate(BinaryExpression, Expression, UnaryExpression)` | 137 |
| consumed | `PowerOfZeroOrOne` | `AdditionWithZero(BinaryExpression, Expression, ConstantExpression)` | 137 |
| via | `DivisionWithNegate(BinaryExpression, UnaryExpression, Expression)` | `DivisionOfDivision(BinaryExpression, Expression, BinaryExpression)` | 136 |
| consumed | `DivisionOfConstants` | `DivisionWithNegate(BinaryExpression, Expression, UnaryExpression)` | 136 |
| via | `FlattenAdditiveChain` | `MultiplicationOfEqualsElements(BinaryExpression, Expression, Expression)` | 135 |
| consumed | `MultiplicationOfEqualsElements(BinaryExpression, Expression, Expression)` | `FlattenAdditiveChain` | 134 |
| consumed | `FlattenAdditiveChain` | `AdditionWithNegate(BinaryExpression, UnaryExpression, Expression)` | 134 |
| via | `DivisionWithNegate(BinaryExpression, Expression, UnaryExpression)` | `DivisionOfDivision(BinaryExpression, BinaryExpression, Expression)` | 134 |
| consumed | `DivisionOfConstants` | `Multiplication(BinaryExpression, Expression, ConstantExpression)` | 127 |
| consumed | `DivisionOfConstants` | `DivisionWithNegate(BinaryExpression, UnaryExpression, Expression)` | 127 |
| via | `Multiplication(BinaryExpression, Expression, ConstantExpression)` | `Multiplication(BinaryExpression, ConstantExpression, BinaryExpression)` | 124 |
| consumed | `Multiplication(BinaryExpression, ConstantExpression, BinaryExpression)` | `Multiplication(BinaryExpression, Expression, ConstantExpression)` | 124 |
| via | `DivisionOfDivision(BinaryExpression, Expression, BinaryExpression)` | `MultiplicationOfEqualsElements(BinaryExpression, Expression, Expression)` | 123 |
| consumed | `MultiplicationOfEqualsElements(BinaryExpression, Expression, Expression)` | `DivisionOfDivision(BinaryExpression, Expression, BinaryExpression)` | 123 |
| via | `SubstractionWithAddition` | `SubstractionWithAddition` | 121 |
| via | `DivisionOfDivision(BinaryExpression, Expression, BinaryExpression)` | `DivisionWithNegate(BinaryExpression, UnaryExpression, Expression)` | 120 |
| consumed | `DivisionWithNegate(BinaryExpression, UnaryExpression, Expression)` | `DivisionOfDivision(BinaryExpression, Expression, BinaryExpression)` | 120 |
| consumed | `SubstractionOfConstants` | `MultiplicationWithZeroOrOne(BinaryExpression, Expression, ConstantExpression)` | 115 |
| consumed | `MultiplicationOfConstants` | `Multiplication(BinaryExpression, Expression, ConstantExpression)` | 115 |
| consumed | `FlattenAdditiveChain` | `LogConversionMath` | 99 |
| consumed | `DivideWithZeroOrOne` | `DivideWithZeroOrOne` | 95 |
| consumed | `FlattenAdditiveChain` | `MultiplicationWithZeroOrOne(BinaryExpression, Expression, ConstantExpression)` | 93 |
| consumed | `PowerOfZeroOrOne` | `PowerOfConstants` | 93 |
| via | `DivisionOfDivision(BinaryExpression, BinaryExpression, Expression)` | `MultiplicationOfEqualsElements(BinaryExpression, Expression, Expression)` | 92 |
| consumed | `MultiplicationOfEqualsElements(BinaryExpression, Expression, Expression)` | `DivisionOfDivision(BinaryExpression, BinaryExpression, Expression)` | 92 |
| via | `DivisionOfDivision(BinaryExpression, BinaryExpression, BinaryExpression)` | `DivisionWithNegate(BinaryExpression, Expression, UnaryExpression)` | 91 |
| consumed | `DivisionWithNegate(BinaryExpression, Expression, UnaryExpression)` | `DivisionOfDivision(BinaryExpression, BinaryExpression, BinaryExpression)` | 91 |
| consumed | `SinConversionMath` | `DivisionOfCosAndSinNumber` | 91 |
| consumed | `CosConversionMath` | `DivisionOfCosAndSinNumber` | 91 |
| consumed | `PowerByZeroOrOne` | `AdditionWithZero(BinaryExpression, Expression, ConstantExpression)` | 91 |
| consumed | `PowerByZeroOrOne` | `AdditionWithZero(BinaryExpression, ConstantExpression, Expression)` | 91 |
| consumed | `SubstractionWithZero(BinaryExpression, ConstantExpression, Expression)` | `SubstractionWithAddition` | 89 |
| consumed | `FlattenAdditiveChain` | `Multiplication(BinaryExpression, Expression, ConstantExpression)` | 88 |
| consumed | `PowerByZeroOrOne` | `PowerByZeroOrOne` | 87 |
| consumed | `PowerOfConstants` | `MultiplicationOfConstants` | 84 |
| via | `SubstractionWithAddition` | `SubstractionWithZero(BinaryExpression, ConstantExpression, Expression)` | 84 |
| via | `AdditionOfEqualsElements` | `CosConversionMath` | 82 |
| via | `AdditionOfEqualsElements` | `SinConversionMath` | 82 |
| consumed | `MultiplicationOfConstants` | `MultiplicationWithZeroOrOne(BinaryExpression, ConstantExpression, Expression)` | 81 |
| via | `DivisionOfDivision(BinaryExpression, BinaryExpression, BinaryExpression)` | `DivisionWithNegate(BinaryExpression, UnaryExpression, Expression)` | 81 |
| consumed | `DivisionWithNegate(BinaryExpression, UnaryExpression, Expression)` | `DivisionOfDivision(BinaryExpression, BinaryExpression, BinaryExpression)` | 81 |
| via | `DivisionOfDivision(BinaryExpression, BinaryExpression, Expression)` | `DivideWithZeroOrOne` | 79 |
| consumed | `FlattenAdditiveChain` | `MultiplicationOfEqualsElements(BinaryExpression, Expression, Expression)` | 78 |
| consumed | `MultiplicationOfConstants` | `MultiplicationWithZeroOrOne(BinaryExpression, Expression, ConstantExpression)` | 75 |
| via | `SubstractionOfEqualsElements` | `AdditionWithNegate(BinaryExpression, Expression, UnaryExpression)` | 73 |
| consumed | `DivideWithZeroOrOne` | `DivideWithZero` | 70 |
| via | `SubstractionOfEqualsElements` | `SubstractionWithZero(BinaryExpression, ConstantExpression, Expression)` | 70 |
| consumed | `FlattenAdditiveChain` | `MultiplicationOfConstants` | 69 |
| consumed | `DivisionOfConstants` | `MultiplicationWithZeroOrOne(BinaryExpression, Expression, ConstantExpression)` | 69 |
| consumed | `DivisionOfConstants` | `MultiplicationWithZeroOrOne(BinaryExpression, ConstantExpression, Expression)` | 68 |
| consumed | `FlattenAdditiveChain` | `DivisionOfDivision(BinaryExpression, Expression, BinaryExpression)` | 68 |
| via | `AdditionOfEqualsElements` | `AdditionWithNegate(BinaryExpression, UnaryExpression, Expression)` | 68 |
| consumed | `DivisionOfConstants` | `SubstractionOfConstants` | 66 |
| via | `Multiplication(BinaryExpression, ConstantExpression, BinaryExpression)` | `MultiplicationWithZeroOrOne(BinaryExpression, ConstantExpression, Expression)` | 64 |
| consumed | `MultiplicationWithZeroOrOne(BinaryExpression, ConstantExpression, Expression)` | `Multiplication(BinaryExpression, ConstantExpression, BinaryExpression)` | 64 |
| via | `LogarithmSimplificationAddNumber` | `MultiplicationOfConstants` | 63 |
| consumed | `MultiplicationOfConstants` | `LogarithmSimplificationAddNumber` | 63 |
| consumed | `DivideWithZero` | `MultiplicationOfConstants` | 61 |
| consumed | `FlattenAdditiveChain` | `PowerByZeroOrOne` | 60 |
| via | `AdditionOfEqualsElements` | `SubstractionWithZero(BinaryExpression, ConstantExpression, Expression)` | 60 |
| consumed | `FlattenAdditiveChain` | `MultiplicationWithNegate(BinaryExpression, Expression, UnaryExpression)` | 59 |
| via | `LogarithmSimplificationSubstractNumber` | `DivisionOfConstants` | 59 |
| consumed | `DivisionOfConstants` | `LogarithmSimplificationSubstractNumber` | 59 |
| consumed | `SubstractionOfConstants` | `PowerOfConstants` | 59 |
| consumed | `Multiplication(BinaryExpression, Expression, ConstantExpression)` | `Multiplication(BinaryExpression, ConstantExpression, BinaryExpression)` | 58 |
| consumed | `MultiplicationOfConstants` | `SubstractionOfConstants` | 58 |
| consumed | `Multiplication(BinaryExpression, Expression, ConstantExpression)` | `Multiplication(BinaryExpression, Expression, ConstantExpression)` | 57 |
| consumed | `LogConversionMath` | `AdditionOfEqualsElements` | 57 |
| via | `DivisionWithNegate(BinaryExpression, Expression, UnaryExpression)` | `FlattenAdditiveChain` | 57 |
| consumed | `AdditionOfConstants` | `MultiplicationWithZeroOrOne(BinaryExpression, Expression, ConstantExpression)` | 56 |
| consumed | `MultiplicationWithZeroOrOne(BinaryExpression, ConstantExpression, Expression)` | `MultiplicationOfConstants` | 55 |
| consumed | `Multiplication(BinaryExpression, Expression, ConstantExpression)` | `MultiplicationOfEqualsElements(BinaryExpression, BinaryExpression, Expression)` | 53 |
| consumed | `Multiplication(BinaryExpression, Expression, ConstantExpression)` | `AdditionOfEqualsElements` | 53 |
| via | `PowerByZeroOrOne` | `FlattenAdditiveChain` | 53 |
| consumed | `FlattenAdditiveChain` | `DivideWithZeroOrOne` | 52 |
| consumed | `MultiplicationWithZeroOrOne(BinaryExpression, Expression, ConstantExpression)` | `MultiplicationOfConstants` | 51 |
| via | `Multiplication(BinaryExpression, Expression, ConstantExpression)` | `MultiplicationWithNegate(BinaryExpression, Expression, UnaryExpression)` | 51 |
| consumed | `MultiplicationWithNegate(BinaryExpression, Expression, UnaryExpression)` | `Multiplication(BinaryExpression, Expression, ConstantExpression)` | 51 |
| consumed | `Multiplication(BinaryExpression, Expression, ConstantExpression)` | `MultiplicationOfEqualsElements(BinaryExpression, Expression, BinaryExpression)` | 51 |
| consumed | `PowerByZeroOrOne` | `PowerOfConstants` | 50 |
| via | `AdditionOfEqualsElements` | `AdditionWithNegate(BinaryExpression, Expression, UnaryExpression)` | 50 |
| via | `DivisionOfDivision(BinaryExpression, BinaryExpression, BinaryExpression)` | `FlattenAdditiveChain` | 50 |
| via | `DivisionOfDivision(BinaryExpression, BinaryExpression, Expression)` | `FlattenAdditiveChain` | 49 |
| consumed | `MultiplicationOfConstants` | `DivideWithZero` | 48 |
| consumed | `LogConversionMath` | `SubstractionOfEqualsElements` | 48 |
| via | `SubstractionOfEqualsElements` | `AdditionWithNegate(BinaryExpression, UnaryExpression, Expression)` | 48 |
| consumed | `Multiplication(BinaryExpression, Expression, ConstantExpression)` | `MultiplicationWithZeroOrOne(BinaryExpression, Expression, ConstantExpression)` | 44 |
| consumed | `Multiplication(BinaryExpression, Expression, ConstantExpression)` | `MultiplicationWithZeroOrOne(BinaryExpression, ConstantExpression, Expression)` | 44 |
| consumed | `AdditionOfConstants` | `DivisionOfConstants` | 44 |
| consumed | `PowerOfZeroOrOne` | `PowerOfZeroOrOne` | 43 |
| via | `MultiplicationOfEqualsElements(BinaryExpression, BinaryExpression, Expression)` | `FlattenAdditiveChain` | 43 |
| consumed | `FlattenAdditiveChain` | `SinConversionMath` | 42 |
| consumed | `FlattenAdditiveChain` | `CosConversionMath` | 42 |
| consumed | `DivisionOfConstants` | `PowerOfConstants` | 42 |
| via | `MultiplicationOfEqualsElements(BinaryExpression, Expression, BinaryExpression)` | `FlattenAdditiveChain` | 42 |
| consumed | `FlattenAdditiveChain` | `AdditionOfEqualsElements` | 41 |
| consumed | `DivisionWithNegate(BinaryExpression, UnaryExpression, Expression)` | `DivisionWithNegate(BinaryExpression, Expression, UnaryExpression)` | 41 |
| consumed | `DivideWithZeroOrOne` | `DivisionOfDivision(BinaryExpression, BinaryExpression, BinaryExpression)` | 41 |
| consumed | `AdditionOfConstants` | `PowerOfConstants` | 40 |
| via | `DivisionOfDivision(BinaryExpression, BinaryExpression, BinaryExpression)` | `DivideWithZeroOrOne` | 39 |
| consumed | `MultiplicationWithZeroOrOne(BinaryExpression, Expression, ConstantExpression)` | `MultiplicationWithZeroOrOne(BinaryExpression, ConstantExpression, Expression)` | 37 |
| consumed | `DivisionOfDivision(BinaryExpression, Expression, BinaryExpression)` | `PowerByZeroOrOne` | 37 |
| via | `DivisionWithNegate(BinaryExpression, UnaryExpression, Expression)` | `FlattenAdditiveChain` | 37 |
| consumed | `MultiplicationWithZeroOrOne(BinaryExpression, Expression, ConstantExpression)` | `MultiplicationWithZeroOrOne(BinaryExpression, Expression, ConstantExpression)` | 36 |
| consumed | `MultiplicationWithZeroOrOne(BinaryExpression, ConstantExpression, Expression)` | `MultiplicationWithZeroOrOne(BinaryExpression, Expression, ConstantExpression)` | 36 |
| consumed | `FlattenAdditiveChain` | `AdditionWithNegate(BinaryExpression, Expression, UnaryExpression)` | 35 |
| consumed | `SubstractionWithAddition` | `AdditionWithNegate(BinaryExpression, Expression, UnaryExpression)` | 35 |
| via | `MultiplicationOfEqualsElements(BinaryExpression, Expression, BinaryExpression)` | `MultiplicationOfEqualsElements(BinaryExpression, Expression, Expression)` | 34 |
| via | `AdditionWithNegate(BinaryExpression, UnaryExpression, Expression)` | `FlattenAdditiveChain` | 34 |
| consumed | `MultiplicationWithZeroOrOne(BinaryExpression, Expression, ConstantExpression)` | `DivisionWithNegate(BinaryExpression, UnaryExpression, Expression)` | 34 |
| consumed | `MultiplicationWithZeroOrOne(BinaryExpression, Expression, ConstantExpression)` | `AdditionOfConstants` | 33 |
| via | `LogarithmSimplificationAddNumber` | `Multiplication(BinaryExpression, Expression, ConstantExpression)` | 33 |
| consumed | `Multiplication(BinaryExpression, Expression, ConstantExpression)` | `LogarithmSimplificationAddNumber` | 33 |
| consumed | `FlattenAdditiveChain` | `SubstractionWithNegate(BinaryExpression, Expression, UnaryExpression)` | 33 |
| consumed | `FlattenAdditiveChain` | `DivisionOfConstants` | 33 |
| consumed | `SubstractionWithNegate(BinaryExpression, UnaryExpression, Expression)` | `AdditionWithNegate(BinaryExpression, Expression, UnaryExpression)` | 33 |
| via | `AdditionWithNegate(BinaryExpression, Expression, UnaryExpression)` | `SubstractionWithAddition` | 33 |
| consumed | `MultiplicationWithZeroOrOne(BinaryExpression, Expression, ConstantExpression)` | `Multiplication(BinaryExpression, Expression, ConstantExpression)` | 32 |
| via | `LogarithmSimplificationSubstractNumber` | `FlattenAdditiveChain` | 32 |
| via | `SubstractionWithNegate(BinaryExpression, Expression, UnaryExpression)` | `FlattenAdditiveChain` | 32 |
| via | `MultiplicationOfEqualsElements(BinaryExpression, Expression, Expression)` | `AdditionWithNegate(BinaryExpression, Expression, UnaryExpression)` | 32 |
| consumed | `SubstractionWithZero(BinaryExpression, ConstantExpression, Expression)` | `AdditionWithNegate(BinaryExpression, UnaryExpression, Expression)` | 32 |
| consumed | `MultiplicationWithZeroOrOne(BinaryExpression, ConstantExpression, Expression)` | `DivisionOfConstants` | 31 |
| consumed | `DivisionOfDivision(BinaryExpression, Expression, BinaryExpression)` | `DivisionWithNegate(BinaryExpression, Expression, UnaryExpression)` | 31 |
| consumed | `FlattenAdditiveChain` | `MultiplicationOfEqualsElements(BinaryExpression, Expression, BinaryExpression)` | 30 |
| consumed | `FlattenAdditiveChain` | `PowerOfZeroOrOne` | 30 |
| via | `AdditionWithNegate(BinaryExpression, Expression, UnaryExpression)` | `SubstractionWithNegate(BinaryExpression, UnaryExpression, Expression)` | 30 |
| consumed | `MultiplicationWithZeroOrOne(BinaryExpression, ConstantExpression, Expression)` | `MultiplicationWithZeroOrOne(BinaryExpression, ConstantExpression, Expression)` | 29 |
| via | `DivisionWithNegate(BinaryExpression, Expression, UnaryExpression)` | `DivisionWithNegate(BinaryExpression, UnaryExpression, Expression)` | 29 |
| consumed | `MultiplicationWithZeroOrOne(BinaryExpression, Expression, ConstantExpression)` | `DivisionOfConstants` | 29 |
| via | `MultiplicationOfEqualsElements(BinaryExpression, Expression, Expression)` | `SubstractionWithZero(BinaryExpression, ConstantExpression, Expression)` | 29 |
| consumed | `SubstractionOfConstants` | `AdditionWithZero(BinaryExpression, Expression, ConstantExpression)` | 28 |
| consumed | `MultiplicationWithZeroOrOne(BinaryExpression, ConstantExpression, Expression)` | `Multiplication(BinaryExpression, Expression, ConstantExpression)` | 28 |
| via | `PowerByZeroOrOne` | `DivisionOfDivision(BinaryExpression, Expression, BinaryExpression)` | 28 |
| consumed | `MultiplicationWithZeroOrOne(BinaryExpression, ConstantExpression, Expression)` | `DivisionWithNegate(BinaryExpression, UnaryExpression, Expression)` | 28 |
| via | `MultiplicationOfEqualsElements(BinaryExpression, BinaryExpression, Expression)` | `MultiplicationOfEqualsElements(BinaryExpression, Expression, Expression)` | 27 |
| consumed | `MultiplicationWithZeroOrOne(BinaryExpression, ConstantExpression, Expression)` | `MultiplicationWithNegate(BinaryExpression, Expression, UnaryExpression)` | 27 |
| consumed | `DivideWithZeroOrOne` | `Multiplication(BinaryExpression, Expression, ConstantExpression)` | 27 |
| via | `MultiplicationWithNegate(BinaryExpression, Expression, UnaryExpression)` | `FlattenAdditiveChain` | 27 |
| via | `LogarithmSimplificationAddNumber` | `FlattenAdditiveChain` | 27 |
| consumed | `AdditionWithNegate(BinaryExpression, Expression, UnaryExpression)` | `AdditionWithNegate(BinaryExpression, Expression, UnaryExpression)` | 27 |
| consumed | `Multiplication(BinaryExpression, Expression, ConstantExpression)` | `DivideWithZeroOrOne` | 26 |
| consumed | `DivideWithZeroOrOne` | `MultiplicationWithNegate(BinaryExpression, Expression, UnaryExpression)` | 25 |
| consumed | `DivisionOfDivision(BinaryExpression, Expression, BinaryExpression)` | `DivisionOfDivision(BinaryExpression, BinaryExpression, BinaryExpression)` | 25 |
| consumed | `MultiplicationWithZeroOrOne(BinaryExpression, Expression, ConstantExpression)` | `MultiplicationWithNegate(BinaryExpression, Expression, UnaryExpression)` | 24 |
| consumed | `PowerByZeroOrOne` | `PowerOfZeroOrOne` | 24 |
| consumed | `SubstractionWithZero(BinaryExpression, ConstantExpression, Expression)` | `SubstractionWithZero(BinaryExpression, Expression, ConstantExpression)` | 24 |
| consumed | `SubstractionWithZero(BinaryExpression, Expression, ConstantExpression)` | `SubstractionWithZero(BinaryExpression, ConstantExpression, Expression)` | 24 |
| via | `AdditionOfCos2andSin2Number` | `FlattenAdditiveChain` | 24 |
| consumed | `FlattenAdditiveChain` | `AdditionOfCos2andSin2Number` | 24 |
| consumed | `FlattenAdditiveChain` | `DivideWithZero` | 24 |
| consumed | `FlattenAdditiveChain` | `MultiplicationOfEqualsElements(BinaryExpression, BinaryExpression, Expression)` | 24 |
| consumed | `AdditionWithNegate(BinaryExpression, Expression, UnaryExpression)` | `AdditionWithNegate(BinaryExpression, UnaryExpression, Expression)` | 24 |
| consumed | `DivideWithZeroOrOne` | `MultiplicationWithZeroOrOne(BinaryExpression, Expression, ConstantExpression)` | 23 |
| consumed | `DivisionOfDivision(BinaryExpression, Expression, BinaryExpression)` | `DivisionOfDivision(BinaryExpression, Expression, BinaryExpression)` | 23 |
| via | `DivisionWithNegate(BinaryExpression, Expression, UnaryExpression)` | `DivisionOfDivision(BinaryExpression, Expression, BinaryExpression)` | 23 |
| consumed | `SubstractionWithZero(BinaryExpression, Expression, ConstantExpression)` | `SubstractionOfEqualsElements` | 22 |
| consumed | `MultiplicationOfConstants` | `PowerOfConstants` | 22 |
| consumed | `AdditionOfConstants` | `SubstractionWithAddition` | 22 |
| consumed | `AdditionOfConstants` | `SubstractionWithZero(BinaryExpression, Expression, ConstantExpression)` | 21 |
| consumed | `SubstractionOfConstants` | `MultiplicationWithZeroOrOne(BinaryExpression, ConstantExpression, Expression)` | 20 |
| consumed | `AdditionOfConstants` | `SubstractionWithZero(BinaryExpression, ConstantExpression, Expression)` | 19 |
| consumed | `DivideWithZeroOrOne` | `MultiplicationWithZeroOrOne(BinaryExpression, ConstantExpression, Expression)` | 19 |
| consumed | `MultiplicationWithZeroOrOne(BinaryExpression, ConstantExpression, Expression)` | `DivideWithZeroOrOne` | 19 |
| via | `LogarithmSimplificationAddNumber` | `MultiplicationWithZeroOrOne(BinaryExpression, Expression, ConstantExpression)` | 19 |
| consumed | `MultiplicationWithZeroOrOne(BinaryExpression, Expression, ConstantExpression)` | `LogarithmSimplificationAddNumber` | 19 |
| consumed | `FlattenAdditiveChain` | `DivisionOfDivision(BinaryExpression, BinaryExpression, Expression)` | 19 |
| consumed | `SubstractionOfConstants` | `LogConversionMath` | 19 |
| via | `MultiplicationWithNegate(BinaryExpression, UnaryExpression, Expression)` | `FlattenAdditiveChain` | 19 |
| via | `LogarithmSimplificationAddNumber` | `MultiplicationWithZeroOrOne(BinaryExpression, ConstantExpression, Expression)` | 18 |
| consumed | `MultiplicationWithZeroOrOne(BinaryExpression, ConstantExpression, Expression)` | `LogarithmSimplificationAddNumber` | 18 |
| consumed | `FlattenAdditiveChain` | `PowerOfConstants` | 18 |
| consumed | `DivisionWithNegate(BinaryExpression, Expression, UnaryExpression)` | `DivisionWithNegate(BinaryExpression, Expression, UnaryExpression)` | 18 |
| consumed | `MultiplicationWithZeroOrOne(BinaryExpression, ConstantExpression, Expression)` | `AdditionWithZero(BinaryExpression, Expression, ConstantExpression)` | 17 |
| consumed | `MultiplicationWithZeroOrOne(BinaryExpression, Expression, ConstantExpression)` | `DivideWithZero` | 17 |
| consumed | `AdditionOfConstants` | `AdditionOfConstants` | 17 |
| consumed | `FlattenAdditiveChain` | `DivisionWithNegate(BinaryExpression, Expression, UnaryExpression)` | 17 |
| consumed | `MultiplicationWithZeroOrOne(BinaryExpression, Expression, ConstantExpression)` | `DivideWithZeroOrOne` | 16 |
| consumed | `FlattenAdditiveChain` | `SubstractionOfConstants` | 16 |
| consumed | `DivisionOfDivision(BinaryExpression, BinaryExpression, Expression)` | `DivisionOfDivision(BinaryExpression, Expression, BinaryExpression)` | 16 |
| via | `DivisionOfCosAndSinNumber` | `FlattenAdditiveChain` | 16 |
| consumed | `DivisionOfDivision(BinaryExpression, Expression, BinaryExpression)` | `DivideWithZeroOrOne` | 16 |
| consumed | `DivisionOfConstants` | `LogConversionMath` | 16 |
| consumed | `AdditionWithNegate(BinaryExpression, UnaryExpression, Expression)` | `AdditionWithNegate(BinaryExpression, UnaryExpression, Expression)` | 16 |
| via | `MultiplicationWithNegate(BinaryExpression, Expression, UnaryExpression)` | `MultiplicationOfEqualsElements(BinaryExpression, Expression, Expression)` | 15 |
| consumed | `MultiplicationOfEqualsElements(BinaryExpression, Expression, Expression)` | `MultiplicationWithNegate(BinaryExpression, Expression, UnaryExpression)` | 15 |
| consumed | `MultiplicationWithZeroOrOne(BinaryExpression, ConstantExpression, Expression)` | `MultiplicationWithNegate(BinaryExpression, UnaryExpression, Expression)` | 15 |
| consumed | `DivideWithZeroOrOne` | `MultiplicationWithNegate(BinaryExpression, UnaryExpression, Expression)` | 15 |
| consumed | `DivideWithZero` | `MultiplicationWithZeroOrOne(BinaryExpression, ConstantExpression, Expression)` | 15 |
| consumed | `DivisionOfConstants` | `SubstractionWithAddition` | 15 |
| consumed | `FlattenAdditiveChain` | `DivisionWithNegate(BinaryExpression, UnaryExpression, Expression)` | 14 |
| via | `AdditionWithNegate(BinaryExpression, Expression, UnaryExpression)` | `FlattenAdditiveChain` | 14 |
| consumed | `FlattenAdditiveChain` | `DivisionOfCosAndSinNumber` | 14 |
| consumed | `DivisionOfDivision(BinaryExpression, BinaryExpression, Expression)` | `DivisionWithNegate(BinaryExpression, UnaryExpression, Expression)` | 14 |
| consumed | `DivisionOfDivision(BinaryExpression, Expression, BinaryExpression)` | `Multiplication(BinaryExpression, Expression, ConstantExpression)` | 14 |
| consumed | `MultiplicationOfEqualsElements(BinaryExpression, Expression, BinaryExpression)` | `DivisionOfDivision(BinaryExpression, Expression, BinaryExpression)` | 14 |
| consumed | `FlattenAdditiveChain` | `Multiplication(BinaryExpression, ConstantExpression, BinaryExpression)` | 13 |
| consumed | `MultiplicationOfEqualsElements(BinaryExpression, Expression, Expression)` | `Multiplication(BinaryExpression, Expression, ConstantExpression)` | 13 |
| consumed | `MultiplicationWithZeroOrOne(BinaryExpression, ConstantExpression, Expression)` | `AdditionWithZero(BinaryExpression, ConstantExpression, Expression)` | 13 |
| consumed | `MultiplicationWithZeroOrOne(BinaryExpression, ConstantExpression, Expression)` | `DivideWithZero` | 13 |
| via | `LogarithmSimplificationSubstractNumber` | `DivideWithZeroOrOne` | 13 |
| consumed | `DivideWithZeroOrOne` | `LogarithmSimplificationSubstractNumber` | 13 |
| consumed | `DivisionOfDivision(BinaryExpression, Expression, BinaryExpression)` | `SubstractionWithAddition` | 13 |
| via | `DivisionOfDivision(BinaryExpression, Expression, BinaryExpression)` | `MultiplicationOfEqualsElements(BinaryExpression, Expression, BinaryExpression)` | 13 |
| consumed | `AdditionOfConstants` | `LogConversionMath` | 13 |
| consumed | `MultiplicationWithZeroOrOne(BinaryExpression, Expression, ConstantExpression)` | `MultiplicationWithNegate(BinaryExpression, UnaryExpression, Expression)` | 12 |
| consumed | `DivideWithZero` | `MultiplicationWithZeroOrOne(BinaryExpression, Expression, ConstantExpression)` | 12 |
| via | `AdditionWithNegate(BinaryExpression, UnaryExpression, Expression)` | `SubstractionOfEqualsElements` | 12 |
| consumed | `SubstractionOfEqualsElements` | `AdditionWithNegate(BinaryExpression, UnaryExpression, Expression)` | 12 |
| consumed | `DivideWithZero` | `DivisionWithNegate(BinaryExpression, UnaryExpression, Expression)` | 12 |
| consumed | `DivisionOfDivision(BinaryExpression, BinaryExpression, BinaryExpression)` | `DivisionOfDivision(BinaryExpression, Expression, BinaryExpression)` | 12 |
| consumed | `DivisionOfDivision(BinaryExpression, Expression, BinaryExpression)` | `DivisionOfDivision(BinaryExpression, BinaryExpression, Expression)` | 12 |
| consumed | `SubstractionOfConstants` | `PowerByZeroOrOne` | 12 |
| via | `DivisionWithNegate(BinaryExpression, UnaryExpression, Expression)` | `DivisionOfDivision(BinaryExpression, BinaryExpression, Expression)` | 12 |
| consumed | `PowerOfConstants` | `SubstractionOfConstants` | 12 |
| consumed | `SubstractionWithAddition` | `SubstractionWithZero(BinaryExpression, ConstantExpression, Expression)` | 12 |
| via | `AdditionWithZero(BinaryExpression, Expression, ConstantExpression)` | `FlattenAdditiveChain` | 12 |
| consumed | `DivisionOfDivision(BinaryExpression, BinaryExpression, BinaryExpression)` | `DivisionWithNegate(BinaryExpression, Expression, UnaryExpression)` | 12 |
| via | `DivisionOfDivision(BinaryExpression, BinaryExpression, BinaryExpression)` | `MultiplicationOfEqualsElements(BinaryExpression, BinaryExpression, Expression)` | 12 |
| consumed | `MultiplicationOfEqualsElements(BinaryExpression, BinaryExpression, Expression)` | `DivisionOfDivision(BinaryExpression, BinaryExpression, BinaryExpression)` | 12 |
| via | `MultiplicationWithNegate(BinaryExpression, UnaryExpression, Expression)` | `MultiplicationOfEqualsElements(BinaryExpression, Expression, Expression)` | 11 |
| consumed | `MultiplicationOfEqualsElements(BinaryExpression, Expression, Expression)` | `MultiplicationWithNegate(BinaryExpression, UnaryExpression, Expression)` | 11 |
| consumed | `MultiplicationWithZeroOrOne(BinaryExpression, ConstantExpression, Expression)` | `AdditionWithNegate(BinaryExpression, UnaryExpression, Expression)` | 11 |
| via | `MultiplicationOfEqualsElements(BinaryExpression, Expression, Expression)` | `AdditionWithNegate(BinaryExpression, UnaryExpression, Expression)` | 11 |
| consumed | `DivisionOfDivision(BinaryExpression, BinaryExpression, BinaryExpression)` | `DivisionOfDivision(BinaryExpression, BinaryExpression, Expression)` | 11 |
| via | `SubstractionWithZero(BinaryExpression, ConstantExpression, Expression)` | `SubstractionWithZero(BinaryExpression, ConstantExpression, Expression)` | 11 |
| via | `SubstractionWithZero(BinaryExpression, ConstantExpression, Expression)` | `AdditionWithNegate(BinaryExpression, Expression, UnaryExpression)` | 11 |
| consumed | `MultiplicationWithZeroOrOne(BinaryExpression, Expression, ConstantExpression)` | `SubstractionOfConstants` | 11 |
| consumed | `SubstractionWithZero(BinaryExpression, ConstantExpression, Expression)` | `SubstractionWithNegate(BinaryExpression, Expression, UnaryExpression)` | 11 |
| via | `AdditionWithNegate(BinaryExpression, UnaryExpression, Expression)` | `SubstractionWithZero(BinaryExpression, ConstantExpression, Expression)` | 11 |
| consumed | `MultiplicationOfConstants` | `LogConversionMath` | 10 |
| consumed | `DivisionOfDivision(BinaryExpression, BinaryExpression, Expression)` | `DivisionOfDivision(BinaryExpression, BinaryExpression, Expression)` | 10 |
| consumed | `SubstractionOfConstants` | `SinConversionMath` | 10 |
| consumed | `SubstractionOfConstants` | `CosConversionMath` | 10 |
| consumed | `FlattenAdditiveChain` | `SubstractionWithNegate(BinaryExpression, UnaryExpression, Expression)` | 10 |
| consumed | `MultiplicationWithZeroOrOne(BinaryExpression, Expression, ConstantExpression)` | `DivisionWithNegate(BinaryExpression, Expression, UnaryExpression)` | 10 |
| consumed | `DivisionOfConstants` | `AdditionOfConstants` | 10 |
| consumed | `SubstractionWithZero(BinaryExpression, Expression, ConstantExpression)` | `SubstractionWithAddition` | 10 |
| consumed | `DivisionOfDivision(BinaryExpression, BinaryExpression, Expression)` | `Multiplication(BinaryExpression, Expression, ConstantExpression)` | 10 |
| via | `AdditionWithNegate(BinaryExpression, UnaryExpression, Expression)` | `AdditionWithNegate(BinaryExpression, Expression, UnaryExpression)` | 10 |
| via | `AdditionWithNegate(BinaryExpression, UnaryExpression, Expression)` | `AdditionWithNegate(BinaryExpression, UnaryExpression, Expression)` | 10 |
| consumed | `MultiplicationOfEqualsElements(BinaryExpression, Expression, Expression)` | `MultiplicationWithZeroOrOne(BinaryExpression, Expression, ConstantExpression)` | 9 |
| consumed | `MultiplicationOfEqualsElements(BinaryExpression, Expression, Expression)` | `MultiplicationWithZeroOrOne(BinaryExpression, ConstantExpression, Expression)` | 9 |
| consumed | `MultiplicationWithZeroOrOne(BinaryExpression, Expression, ConstantExpression)` | `AdditionWithNegate(BinaryExpression, UnaryExpression, Expression)` | 9 |
| consumed | `PowerOfConstants` | `DivisionOfConstants` | 9 |
| consumed | `MultiplicationOfConstants` | `PowerByZeroOrOne` | 9 |
| consumed | `FlattenAdditiveChain` | `SubstractionWithZero(BinaryExpression, ConstantExpression, Expression)` | 9 |
| consumed | `DivideWithZero` | `PowerOfConstants` | 9 |
| via | `SubstractionWithAddition` | `SubstractionOfEqualsElements` | 9 |
| consumed | `SubstractionOfEqualsElements` | `SubstractionWithAddition` | 9 |
| consumed | `SubstractionWithNegate(BinaryExpression, Expression, UnaryExpression)` | `SubstractionWithAddition` | 9 |
| consumed | `FlattenAdditiveChain` | `AdditionWithZero(BinaryExpression, Expression, ConstantExpression)` | 9 |
| consumed | `AdditionOfConstants` | `SinConversionMath` | 9 |
| consumed | `AdditionOfConstants` | `CosConversionMath` | 9 |
| consumed | `DivideWithZero` | `SubstractionOfConstants` | 9 |
| consumed | `DivisionOfDivision(BinaryExpression, BinaryExpression, Expression)` | `DivisionOfDivision(BinaryExpression, BinaryExpression, BinaryExpression)` | 9 |
| consumed | `MultiplicationOfConstants` | `SubstractionWithZero(BinaryExpression, ConstantExpression, Expression)` | 9 |
| consumed | `DivisionOfConstants` | `SinConversionMath` | 9 |
| consumed | `DivisionOfConstants` | `CosConversionMath` | 9 |
| consumed | `FlattenAdditiveChain` | `MultiplicationWithNegate(BinaryExpression, UnaryExpression, Expression)` | 9 |
| consumed | `DivisionOfDivision(BinaryExpression, BinaryExpression, Expression)` | `PowerByZeroOrOne` | 9 |
| via | `DivisionOfDivision(BinaryExpression, Expression, BinaryExpression)` | `AdditionWithNegate(BinaryExpression, Expression, UnaryExpression)` | 9 |
| consumed | `FlattenAdditiveChain` | `SubstractionOfEqualsElements` | 9 |
| consumed | `DivisionOfDivision(BinaryExpression, Expression, BinaryExpression)` | `LogConversionMath` | 8 |
| consumed | `DivisionOfDivision(BinaryExpression, BinaryExpression, Expression)` | `LogConversionMath` | 8 |
| via | `AdditionWithNegate(BinaryExpression, Expression, UnaryExpression)` | `LogConversionMath` | 8 |
| consumed | `PowerOfConstants` | `MultiplicationWithZeroOrOne(BinaryExpression, Expression, ConstantExpression)` | 8 |
| via | `DivisionOfDivision(BinaryExpression, BinaryExpression, BinaryExpression)` | `MultiplicationOfEqualsElements(BinaryExpression, Expression, BinaryExpression)` | 8 |
| consumed | `MultiplicationOfEqualsElements(BinaryExpression, Expression, BinaryExpression)` | `DivisionOfDivision(BinaryExpression, BinaryExpression, BinaryExpression)` | 8 |
| consumed | `MultiplicationOfConstants` | `SubstractionWithZero(BinaryExpression, Expression, ConstantExpression)` | 8 |
| via | `DivisionWithNegate(BinaryExpression, Expression, UnaryExpression)` | `DivisionOfDivision(BinaryExpression, BinaryExpression, BinaryExpression)` | 8 |
| consumed | `DivisionOfConstants` | `SubstractionWithZero(BinaryExpression, ConstantExpression, Expression)` | 8 |
| consumed | `DivisionOfDivision(BinaryExpression, BinaryExpression, BinaryExpression)` | `DivisionWithNegate(BinaryExpression, UnaryExpression, Expression)` | 8 |
| consumed | `FlattenAdditiveChain` | `SubstractionWithZero(BinaryExpression, Expression, ConstantExpression)` | 8 |
| consumed | `MultiplicationOfEqualsElements(BinaryExpression, Expression, Expression)` | `MultiplicationOfEqualsElements(BinaryExpression, Expression, Expression)` | 7 |
| consumed | `MultiplicationWithZeroOrOne(BinaryExpression, ConstantExpression, Expression)` | `MultiplicationOfEqualsElements(BinaryExpression, Expression, Expression)` | 7 |
| consumed | `MultiplicationOfEqualsElements(BinaryExpression, Expression, Expression)` | `DivideWithZeroOrOne` | 7 |
| via | `LogarithmSimplificationSubstractNumber` | `DivideWithZero` | 7 |
| consumed | `DivideWithZero` | `LogarithmSimplificationSubstractNumber` | 7 |
| consumed | `DivisionOfDivision(BinaryExpression, BinaryExpression, BinaryExpression)` | `PowerByZeroOrOne` | 7 |
| via | `DivisionOfDivision(BinaryExpression, Expression, BinaryExpression)` | `Multiplication(BinaryExpression, ConstantExpression, BinaryExpression)` | 7 |
| consumed | `Multiplication(BinaryExpression, ConstantExpression, BinaryExpression)` | `DivisionOfDivision(BinaryExpression, Expression, BinaryExpression)` | 7 |
| consumed | `AdditionOfConstants` | `MultiplicationWithZeroOrOne(BinaryExpression, ConstantExpression, Expression)` | 7 |
| consumed | `SubstractionWithAddition` | `DivisionOfDivision(BinaryExpression, Expression, BinaryExpression)` | 7 |
| consumed | `SubstractionWithZero(BinaryExpression, ConstantExpression, Expression)` | `DivisionWithNegate(BinaryExpression, Expression, UnaryExpression)` | 7 |
| consumed | `SubstractionWithNegate(BinaryExpression, UnaryExpression, Expression)` | `SubstractionWithNegate(BinaryExpression, Expression, UnaryExpression)` | 7 |
| consumed | `DivisionOfDivision(BinaryExpression, BinaryExpression, Expression)` | `DivideWithZeroOrOne` | 7 |
| consumed | `DivisionOfDivision(BinaryExpression, BinaryExpression, BinaryExpression)` | `SubstractionWithAddition` | 7 |
| consumed | `AdditionOfConstants` | `DivisionOfDivision(BinaryExpression, Expression, BinaryExpression)` | 7 |
| consumed | `DivisionOfConstants` | `SubstractionWithZero(BinaryExpression, Expression, ConstantExpression)` | 7 |
| consumed | `DivisionOfDivision(BinaryExpression, Expression, BinaryExpression)` | `PowerOfZeroOrOne` | 7 |
| via | `DivisionOfDivision(BinaryExpression, BinaryExpression, BinaryExpression)` | `Multiplication(BinaryExpression, ConstantExpression, BinaryExpression)` | 7 |
| consumed | `Multiplication(BinaryExpression, ConstantExpression, BinaryExpression)` | `DivisionOfDivision(BinaryExpression, BinaryExpression, BinaryExpression)` | 7 |
| consumed | `DivisionOfDivision(BinaryExpression, BinaryExpression, Expression)` | `MultiplicationWithZeroOrOne(BinaryExpression, Expression, ConstantExpression)` | 7 |
| via | `DivisionOfDivision(BinaryExpression, BinaryExpression, Expression)` | `MultiplicationOfEqualsElements(BinaryExpression, BinaryExpression, Expression)` | 7 |
| consumed | `MultiplicationOfEqualsElements(BinaryExpression, BinaryExpression, Expression)` | `DivisionOfDivision(BinaryExpression, BinaryExpression, Expression)` | 7 |
| consumed | `DivisionOfDivision(BinaryExpression, BinaryExpression, Expression)` | `SubstractionWithAddition` | 7 |
| via | `DivisionOfDivision(BinaryExpression, Expression, BinaryExpression)` | `SubstractionWithZero(BinaryExpression, ConstantExpression, Expression)` | 7 |
| consumed | `DivisionOfDivision(BinaryExpression, BinaryExpression, BinaryExpression)` | `SubstractionWithNegate(BinaryExpression, UnaryExpression, Expression)` | 7 |
| consumed | `MultiplicationWithZeroOrOne(BinaryExpression, Expression, ConstantExpression)` | `MultiplicationOfEqualsElements(BinaryExpression, Expression, Expression)` | 6 |
| consumed | `DivideWithZeroOrOne` | `MultiplicationOfEqualsElements(BinaryExpression, Expression, Expression)` | 6 |
| consumed | `DivideWithZeroOrOne` | `PowerByZeroOrOne` | 6 |
| consumed | `SubstractionOfConstants` | `DivideWithZeroOrOne` | 6 |
| consumed | `SubstractionOfConstants` | `DivisionWithNegate(BinaryExpression, UnaryExpression, Expression)` | 6 |
| consumed | `MultiplicationOfConstants` | `SinConversionMath` | 6 |
| consumed | `MultiplicationOfConstants` | `CosConversionMath` | 6 |
| consumed | `SubstractionWithNegate(BinaryExpression, UnaryExpression, Expression)` | `SubstractionWithNegate(BinaryExpression, UnaryExpression, Expression)` | 6 |
| consumed | `DivisionOfDivision(BinaryExpression, Expression, BinaryExpression)` | `SubstractionWithNegate(BinaryExpression, Expression, UnaryExpression)` | 6 |
| via | `AdditionWithNegate(BinaryExpression, UnaryExpression, Expression)` | `SubstractionWithAddition` | 6 |
| via | `SubstractionWithNegate(BinaryExpression, Expression, UnaryExpression)` | `AdditionWithNegate(BinaryExpression, UnaryExpression, Expression)` | 6 |
| consumed | `SubstractionWithAddition` | `AdditionWithNegate(BinaryExpression, UnaryExpression, Expression)` | 6 |
| consumed | `DivideWithZero` | `SubstractionWithZero(BinaryExpression, Expression, ConstantExpression)` | 6 |
| consumed | `DivisionOfConstants` | `PowerByZeroOrOne` | 6 |
| consumed | `DivisionWithNegate(BinaryExpression, UnaryExpression, Expression)` | `DivisionWithNegate(BinaryExpression, UnaryExpression, Expression)` | 6 |
| consumed | `MultiplicationWithZeroOrOne(BinaryExpression, ConstantExpression, Expression)` | `SubstractionWithZero(BinaryExpression, ConstantExpression, Expression)` | 6 |
| consumed | `MultiplicationWithZeroOrOne(BinaryExpression, ConstantExpression, Expression)` | `SubstractionWithNegate(BinaryExpression, Expression, UnaryExpression)` | 6 |
| consumed | `MultiplicationWithNegate(BinaryExpression, Expression, UnaryExpression)` | `AdditionWithNegate(BinaryExpression, UnaryExpression, Expression)` | 6 |
| via | `DivisionWithNegate(BinaryExpression, UnaryExpression, Expression)` | `DivisionOfDivision(BinaryExpression, BinaryExpression, BinaryExpression)` | 6 |
| consumed | `SubstractionWithAddition` | `Multiplication(BinaryExpression, Expression, ConstantExpression)` | 6 |
| consumed | `MultiplicationOfConstants` | `SubstractionWithAddition` | 6 |
| via | `MultiplicationOfEqualsElements(BinaryExpression, Expression, Expression)` | `LogConversionMath` | 6 |
| via | `SubstractionWithZero(BinaryExpression, ConstantExpression, Expression)` | `AdditionWithNegate(BinaryExpression, UnaryExpression, Expression)` | 6 |
| consumed | `AdditionWithNegate(BinaryExpression, Expression, UnaryExpression)` | `AdditionOfEqualsElements` | 6 |
| consumed | `MultiplicationWithZeroOrOne(BinaryExpression, Expression, ConstantExpression)` | `AdditionWithNegate(BinaryExpression, Expression, UnaryExpression)` | 6 |
| consumed | `MultiplicationWithZeroOrOne(BinaryExpression, ConstantExpression, Expression)` | `AdditionWithNegate(BinaryExpression, Expression, UnaryExpression)` | 5 |
| consumed | `DivisionOfDivision(BinaryExpression, BinaryExpression, BinaryExpression)` | `SubstractionWithNegate(BinaryExpression, Expression, UnaryExpression)` | 5 |
| consumed | `SubstractionWithAddition` | `PowerByZeroOrOne` | 5 |
| consumed | `MultiplicationOfConstants` | `PowerOfZeroOrOne` | 5 |
| consumed | `SubstractionWithNegate(BinaryExpression, UnaryExpression, Expression)` | `SubstractionWithAddition` | 5 |
| consumed | `MultiplicationWithNegate(BinaryExpression, UnaryExpression, Expression)` | `DivisionWithNegate(BinaryExpression, UnaryExpression, Expression)` | 5 |
| consumed | `AdditionWithZero(BinaryExpression, ConstantExpression, Expression)` | `SubstractionWithAddition` | 5 |
| consumed | `SubstractionOfConstants` | `SubstractionWithNegate(BinaryExpression, UnaryExpression, Expression)` | 5 |
| consumed | `DivisionOfDivision(BinaryExpression, Expression, BinaryExpression)` | `MultiplicationWithZeroOrOne(BinaryExpression, ConstantExpression, Expression)` | 5 |
| via | `SubstractionWithZero(BinaryExpression, ConstantExpression, Expression)` | `LogConversionMath` | 5 |
| consumed | `DivisionOfDivision(BinaryExpression, BinaryExpression, BinaryExpression)` | `LogConversionMath` | 5 |
| via | `LogarithmSimplificationSubstractNumber` | `DivisionOfDivision(BinaryExpression, Expression, BinaryExpression)` | 5 |
| consumed | `DivisionOfDivision(BinaryExpression, Expression, BinaryExpression)` | `LogarithmSimplificationSubstractNumber` | 5 |
| consumed | `AdditionOfConstants` | `DivisionOfDivision(BinaryExpression, BinaryExpression, Expression)` | 5 |
| consumed | `DivisionWithNegate(BinaryExpression, Expression, UnaryExpression)` | `MultiplicationWithNegate(BinaryExpression, Expression, UnaryExpression)` | 5 |
| consumed | `DivisionOfDivision(BinaryExpression, Expression, BinaryExpression)` | `SubstractionWithNegate(BinaryExpression, UnaryExpression, Expression)` | 5 |
| consumed | `DivisionWithNegate(BinaryExpression, Expression, UnaryExpression)` | `SubstractionWithNegate(BinaryExpression, Expression, UnaryExpression)` | 5 |
| consumed | `DivisionWithNegate(BinaryExpression, Expression, UnaryExpression)` | `MultiplicationWithNegate(BinaryExpression, UnaryExpression, Expression)` | 5 |
| consumed | `MultiplicationWithZeroOrOne(BinaryExpression, ConstantExpression, Expression)` | `SubstractionWithZero(BinaryExpression, Expression, ConstantExpression)` | 5 |
| consumed | `DivisionOfDivision(BinaryExpression, BinaryExpression, BinaryExpression)` | `DivideWithZero` | 5 |
| consumed | `MultiplicationWithZeroOrOne(BinaryExpression, Expression, ConstantExpression)` | `SubstractionWithZero(BinaryExpression, Expression, ConstantExpression)` | 5 |
| consumed | `DivisionOfDivision(BinaryExpression, Expression, BinaryExpression)` | `SinConversionMath` | 5 |
| consumed | `DivisionOfDivision(BinaryExpression, Expression, BinaryExpression)` | `CosConversionMath` | 5 |
| via | `SubstractionWithNegate(BinaryExpression, UnaryExpression, Expression)` | `AdditionOfEqualsElements` | 5 |
| consumed | `MultiplicationWithNegate(BinaryExpression, Expression, UnaryExpression)` | `SubstractionWithNegate(BinaryExpression, UnaryExpression, Expression)` | 5 |
| consumed | `SubstractionWithAddition` | `SubstractionWithNegate(BinaryExpression, Expression, UnaryExpression)` | 5 |
| consumed | `DivisionOfDivision(BinaryExpression, Expression, BinaryExpression)` | `MultiplicationWithZeroOrOne(BinaryExpression, Expression, ConstantExpression)` | 5 |
| consumed | `DivideWithZeroOrOne` | `SubstractionWithNegate(BinaryExpression, UnaryExpression, Expression)` | 5 |
| consumed | `DivisionWithNegate(BinaryExpression, Expression, UnaryExpression)` | `SubstractionWithNegate(BinaryExpression, UnaryExpression, Expression)` | 5 |
| consumed | `SubstractionOfConstants` | `DivisionOfDivision(BinaryExpression, Expression, BinaryExpression)` | 4 |
| via | `DivisionOfDivision(BinaryExpression, BinaryExpression, Expression)` | `Multiplication(BinaryExpression, ConstantExpression, BinaryExpression)` | 4 |
| consumed | `Multiplication(BinaryExpression, ConstantExpression, BinaryExpression)` | `DivisionOfDivision(BinaryExpression, BinaryExpression, Expression)` | 4 |
| via | `LogarithmSimplificationSubstractNumber` | `DivisionOfDivision(BinaryExpression, BinaryExpression, Expression)` | 4 |
| consumed | `DivisionOfDivision(BinaryExpression, BinaryExpression, Expression)` | `LogarithmSimplificationSubstractNumber` | 4 |
| consumed | `DivisionOfDivision(BinaryExpression, BinaryExpression, BinaryExpression)` | `Multiplication(BinaryExpression, Expression, ConstantExpression)` | 4 |
| consumed | `MultiplicationWithZeroOrOne(BinaryExpression, Expression, ConstantExpression)` | `PowerOfConstants` | 4 |
| consumed | `Multiplication(BinaryExpression, ConstantExpression, BinaryExpression)` | `MultiplicationWithNegate(BinaryExpression, Expression, UnaryExpression)` | 4 |
| consumed | `SubstractionOfConstants` | `Multiplication(BinaryExpression, ConstantExpression, BinaryExpression)` | 4 |
| consumed | `PowerOfZeroOrOne` | `SubstractionOfConstants` | 4 |
| consumed | `PowerByZeroOrOne` | `LogConversionMath` | 4 |
| consumed | `LogConversionMath` | `SubstractionWithZero(BinaryExpression, ConstantExpression, Expression)` | 4 |
| consumed | `LogConversionMath` | `AdditionWithNegate(BinaryExpression, Expression, UnaryExpression)` | 4 |
| consumed | `DivideWithZeroOrOne` | `SubstractionWithNegate(BinaryExpression, Expression, UnaryExpression)` | 4 |
| consumed | `AdditionWithNegate(BinaryExpression, UnaryExpression, Expression)` | `SubstractionWithNegate(BinaryExpression, Expression, UnaryExpression)` | 4 |
| consumed | `PowerByZeroOrOne` | `DivisionOfConstants` | 4 |
| consumed | `Multiplication(BinaryExpression, Expression, ConstantExpression)` | `SubstractionWithAddition` | 4 |
| consumed | `MultiplicationWithZeroOrOne(BinaryExpression, ConstantExpression, Expression)` | `AdditionOfEqualsElements` | 4 |
| consumed | `SubstractionWithNegate(BinaryExpression, UnaryExpression, Expression)` | `DivisionWithNegate(BinaryExpression, Expression, UnaryExpression)` | 4 |
| consumed | `MultiplicationWithZeroOrOne(BinaryExpression, Expression, ConstantExpression)` | `PowerOfZeroOrOne` | 4 |
| consumed | `DivisionOfDivision(BinaryExpression, BinaryExpression, BinaryExpression)` | `DivideWithZeroOrOne` | 4 |
| via | `FlattenAdditiveChain` | `MultiplicationWithNegate(BinaryExpression, Expression, UnaryExpression)` | 4 |
| via | `FlattenAdditiveChain` | `MultiplicationOfEqualsElements(BinaryExpression, BinaryExpression, Expression)` | 4 |
| consumed | `DivisionOfDivision(BinaryExpression, Expression, BinaryExpression)` | `MultiplicationWithNegate(BinaryExpression, Expression, UnaryExpression)` | 4 |
| via | `MultiplicationOfEqualsElements(BinaryExpression, Expression, BinaryExpression)` | `SubstractionWithZero(BinaryExpression, ConstantExpression, Expression)` | 4 |
| via | `MultiplicationOfEqualsElements(BinaryExpression, Expression, BinaryExpression)` | `AdditionWithNegate(BinaryExpression, Expression, UnaryExpression)` | 4 |
| consumed | `MultiplicationWithZeroOrOne(BinaryExpression, ConstantExpression, Expression)` | `SubstractionWithNegate(BinaryExpression, UnaryExpression, Expression)` | 4 |
| consumed | `SubstractionWithAddition` | `SubstractionWithNegate(BinaryExpression, UnaryExpression, Expression)` | 4 |
| consumed | `DivisionOfDivision(BinaryExpression, BinaryExpression, Expression)` | `PowerOfZeroOrOne` | 4 |
| consumed | `FlattenAdditiveChain` | `AdditionWithZero(BinaryExpression, ConstantExpression, Expression)` | 4 |
| consumed | `DivisionWithNegate(BinaryExpression, Expression, UnaryExpression)` | `PowerByZeroOrOne` | 4 |
| via | `SubstractionOfEqualsElements` | `DivideWithZeroOrOne` | 4 |
| consumed | `MultiplicationWithZeroOrOne(BinaryExpression, Expression, ConstantExpression)` | `SubstractionWithNegate(BinaryExpression, UnaryExpression, Expression)` | 4 |
| consumed | `MultiplicationWithZeroOrOne(BinaryExpression, ConstantExpression, Expression)` | `SubstractionWithAddition` | 4 |
| consumed | `MultiplicationWithNegate(BinaryExpression, Expression, UnaryExpression)` | `AdditionWithNegate(BinaryExpression, Expression, UnaryExpression)` | 4 |
| via | `DivisionOfDivision(BinaryExpression, Expression, BinaryExpression)` | `MultiplicationOfEqualsElements(BinaryExpression, BinaryExpression, Expression)` | 4 |
| consumed | `MultiplicationOfEqualsElements(BinaryExpression, BinaryExpression, Expression)` | `DivisionOfDivision(BinaryExpression, Expression, BinaryExpression)` | 4 |
| via | `Multiplication(BinaryExpression, BinaryExpression, BinaryExpression)` | `MultiplicationOfEqualsElements(BinaryExpression, Expression, Expression)` | 4 |
| consumed | `MultiplicationOfEqualsElements(BinaryExpression, Expression, Expression)` | `Multiplication(BinaryExpression, BinaryExpression, BinaryExpression)` | 4 |
| consumed | `DivisionOfDivision(BinaryExpression, BinaryExpression, BinaryExpression)` | `DivisionOfDivision(BinaryExpression, BinaryExpression, BinaryExpression)` | 4 |
| consumed | `SubstractionWithAddition` | `SinConversionMath` | 4 |
| consumed | `SubstractionWithAddition` | `CosConversionMath` | 4 |
| via | `AdditionWithNegate(BinaryExpression, Expression, UnaryExpression)` | `SubstractionOfEqualsElements` | 3 |
| consumed | `SubstractionOfEqualsElements` | `AdditionWithNegate(BinaryExpression, Expression, UnaryExpression)` | 3 |
| consumed | `AdditionWithZero(BinaryExpression, ConstantExpression, Expression)` | `Multiplication(BinaryExpression, Expression, ConstantExpression)` | 3 |
| consumed | `AdditionOfConstants` | `PowerByZeroOrOne` | 3 |
| consumed | `PowerOfConstants` | `LogConversionMath` | 3 |
| via | `SubstractionWithAddition` | `SubstractionWithNegate(BinaryExpression, UnaryExpression, Expression)` | 3 |
| via | `MultiplicationWithNegate(BinaryExpression, Expression, UnaryExpression)` | `Multiplication(BinaryExpression, ConstantExpression, BinaryExpression)` | 3 |
| consumed | `DivisionWithNegate(BinaryExpression, Expression, UnaryExpression)` | `DivisionOfDivision(BinaryExpression, BinaryExpression, Expression)` | 3 |
| consumed | `DivisionWithNegate(BinaryExpression, UnaryExpression, Expression)` | `MultiplicationWithNegate(BinaryExpression, Expression, UnaryExpression)` | 3 |
| consumed | `DivideWithZero` | `SubstractionWithZero(BinaryExpression, ConstantExpression, Expression)` | 3 |
| consumed | `MultiplicationWithZeroOrOne(BinaryExpression, ConstantExpression, Expression)` | `PowerOfConstants` | 3 |
| consumed | `DivisionOfDivision(BinaryExpression, BinaryExpression, Expression)` | `SubstractionWithNegate(BinaryExpression, Expression, UnaryExpression)` | 3 |
| consumed | `SubstractionWithNegate(BinaryExpression, Expression, UnaryExpression)` | `MultiplicationWithZeroOrOne(BinaryExpression, ConstantExpression, Expression)` | 3 |
| consumed | `SubstractionWithAddition` | `MultiplicationWithNegate(BinaryExpression, UnaryExpression, Expression)` | 3 |
| consumed | `DivisionWithNegate(BinaryExpression, UnaryExpression, Expression)` | `MultiplicationWithNegate(BinaryExpression, UnaryExpression, Expression)` | 3 |
| consumed | `DivisionWithNegate(BinaryExpression, UnaryExpression, Expression)` | `DivideWithZeroOrOne` | 3 |
| consumed | `DivideWithZero` | `PowerOfZeroOrOne` | 3 |
| consumed | `DivisionOfConstants` | `PowerOfZeroOrOne` | 3 |
| consumed | `MultiplicationWithZeroOrOne(BinaryExpression, ConstantExpression, Expression)` | `PowerOfZeroOrOne` | 3 |
| consumed | `PowerOfConstants` | `SubstractionWithAddition` | 3 |
| consumed | `DivisionOfDivision(BinaryExpression, BinaryExpression, Expression)` | `DivideWithZero` | 3 |
| consumed | `AdditionOfConstants` | `MultiplicationWithNegate(BinaryExpression, Expression, UnaryExpression)` | 3 |
| consumed | `Multiplication(BinaryExpression, Expression, ConstantExpression)` | `SubstractionWithZero(BinaryExpression, ConstantExpression, Expression)` | 3 |
| consumed | `MultiplicationWithZeroOrOne(BinaryExpression, Expression, ConstantExpression)` | `SubstractionWithAddition` | 3 |
| consumed | `MultiplicationWithNegate(BinaryExpression, Expression, UnaryExpression)` | `FlattenAdditiveChain` | 3 |
| via | `FlattenAdditiveChain` | `MultiplicationOfEqualsElements(BinaryExpression, Expression, BinaryExpression)` | 3 |
| consumed | `MultiplicationOfEqualsElements(BinaryExpression, Expression, BinaryExpression)` | `FlattenAdditiveChain` | 3 |
| consumed | `DivisionOfDivision(BinaryExpression, Expression, BinaryExpression)` | `AdditionWithZero(BinaryExpression, Expression, ConstantExpression)` | 3 |
| consumed | `AdditionOfConstants` | `DivideWithZeroOrOne` | 3 |
| consumed | `DivisionWithNegate(BinaryExpression, UnaryExpression, Expression)` | `AdditionWithNegate(BinaryExpression, UnaryExpression, Expression)` | 3 |
| consumed | `MultiplicationWithZeroOrOne(BinaryExpression, ConstantExpression, Expression)` | `DivisionWithNegate(BinaryExpression, Expression, UnaryExpression)` | 3 |
| consumed | `SubstractionOfConstants` | `DivisionOfDivision(BinaryExpression, BinaryExpression, Expression)` | 3 |
| consumed | `DivisionOfConstants` | `Multiplication(BinaryExpression, ConstantExpression, BinaryExpression)` | 3 |
| consumed | `AdditionWithNegate(BinaryExpression, Expression, UnaryExpression)` | `SubstractionWithAddition` | 3 |
| consumed | `AdditionWithNegate(BinaryExpression, Expression, UnaryExpression)` | `MultiplicationOfEqualsElements(BinaryExpression, Expression, BinaryExpression)` | 3 |
| consumed | `PowerByZeroOrOne` | `SubstractionWithAddition` | 3 |
| consumed | `MultiplicationWithZeroOrOne(BinaryExpression, Expression, ConstantExpression)` | `SubstractionWithNegate(BinaryExpression, Expression, UnaryExpression)` | 3 |
| via | `SubstractionWithNegate(BinaryExpression, UnaryExpression, Expression)` | `AdditionWithNegate(BinaryExpression, Expression, UnaryExpression)` | 3 |
| consumed | `DivisionOfDivision(BinaryExpression, BinaryExpression, BinaryExpression)` | `MultiplicationWithZeroOrOne(BinaryExpression, ConstantExpression, Expression)` | 3 |
| consumed | `MultiplicationWithZeroOrOne(BinaryExpression, ConstantExpression, Expression)` | `SubstractionOfConstants` | 3 |
| consumed | `MultiplicationOfConstants` | `AdditionWithZero(BinaryExpression, ConstantExpression, Expression)` | 3 |
| via | `SubstractionWithSubstraction` | `SubstractionOfConstants` | 3 |
| consumed | `SubstractionOfConstants` | `SubstractionWithSubstraction` | 3 |
| consumed | `SubstractionWithAddition` | `DivideWithZeroOrOne` | 3 |
| consumed | `Multiplication(BinaryExpression, Expression, ConstantExpression)` | `Multiplication(BinaryExpression, BinaryExpression, BinaryExpression)` | 3 |
| consumed | `AdditionWithNegate(BinaryExpression, UnaryExpression, Expression)` | `SubstractionWithAddition` | 3 |
| via | `MultiplicationWithNegate(BinaryExpression, Expression, UnaryExpression)` | `SubstractionWithZero(BinaryExpression, ConstantExpression, Expression)` | 3 |
| via | `MultiplicationWithNegate(BinaryExpression, Expression, UnaryExpression)` | `AdditionWithNegate(BinaryExpression, Expression, UnaryExpression)` | 3 |
| via | `MultiplicationWithNegate(BinaryExpression, Expression, UnaryExpression)` | `MultiplicationOfEqualsElements(BinaryExpression, Expression, BinaryExpression)` | 3 |
| consumed | `MultiplicationOfEqualsElements(BinaryExpression, Expression, BinaryExpression)` | `MultiplicationWithNegate(BinaryExpression, Expression, UnaryExpression)` | 3 |
| consumed | `DivisionWithNegate(BinaryExpression, UnaryExpression, Expression)` | `AdditionWithNegate(BinaryExpression, Expression, UnaryExpression)` | 3 |
| consumed | `MultiplicationWithZeroOrOne(BinaryExpression, ConstantExpression, Expression)` | `PowerByZeroOrOne` | 3 |
| consumed | `SubstractionWithZero(BinaryExpression, ConstantExpression, Expression)` | `MultiplicationWithNegate(BinaryExpression, UnaryExpression, Expression)` | 3 |
| consumed | `DivideWithZeroOrOne` | `SubstractionWithAddition` | 3 |
| consumed | `MultiplicationWithNegate(BinaryExpression, UnaryExpression, Expression)` | `AdditionWithNegate(BinaryExpression, UnaryExpression, Expression)` | 3 |
| consumed | `SubstractionOfConstants` | `AdditionWithZero(BinaryExpression, ConstantExpression, Expression)` | 3 |
| consumed | `SubstractionWithAddition` | `SubstractionWithZero(BinaryExpression, Expression, ConstantExpression)` | 3 |
| consumed | `DivisionWithNegate(BinaryExpression, Expression, UnaryExpression)` | `DivisionWithNegate(BinaryExpression, UnaryExpression, Expression)` | 3 |
| consumed | `SubstractionWithAddition` | `MultiplicationWithZeroOrOne(BinaryExpression, Expression, ConstantExpression)` | 3 |
| consumed | `DivisionOfDivision(BinaryExpression, BinaryExpression, BinaryExpression)` | `MultiplicationWithZeroOrOne(BinaryExpression, Expression, ConstantExpression)` | 2 |
| consumed | `PowerByZeroOrOne` | `DivideWithZeroOrOne` | 2 |
| consumed | `PowerOfConstants` | `DivideWithZero` | 2 |
| consumed | `AdditionWithZero(BinaryExpression, ConstantExpression, Expression)` | `MultiplicationWithZeroOrOne(BinaryExpression, ConstantExpression, Expression)` | 2 |
| consumed | `SubstractionWithAddition` | `MultiplicationWithNegate(BinaryExpression, Expression, UnaryExpression)` | 2 |
| via | `DivisionOfDivision(BinaryExpression, BinaryExpression, Expression)` | `DivisionWithNegate(BinaryExpression, Expression, UnaryExpression)` | 2 |
| consumed | `Multiplication(BinaryExpression, Expression, ConstantExpression)` | `MultiplicationWithNegate(BinaryExpression, UnaryExpression, Expression)` | 2 |
| consumed | `Multiplication(BinaryExpression, Expression, ConstantExpression)` | `DivisionWithNegate(BinaryExpression, Expression, UnaryExpression)` | 2 |
| consumed | `LogConversionMath` | `LogConversionMath` | 2 |
| consumed | `SubstractionOfConstants` | `SubstractionWithNegate(BinaryExpression, Expression, UnaryExpression)` | 2 |
| via | `Multiplication(BinaryExpression, BinaryExpression, BinaryExpression)` | `FlattenAdditiveChain` | 2 |
| via | `DivisionOfDivision(BinaryExpression, Expression, BinaryExpression)` | `Multiplication(BinaryExpression, BinaryExpression, BinaryExpression)` | 2 |
| consumed | `Multiplication(BinaryExpression, BinaryExpression, BinaryExpression)` | `DivisionOfDivision(BinaryExpression, Expression, BinaryExpression)` | 2 |
| consumed | `AdditionWithZero(BinaryExpression, Expression, ConstantExpression)` | `SubstractionWithZero(BinaryExpression, ConstantExpression, Expression)` | 2 |
| consumed | `PowerByZeroOrOne` | `MultiplicationWithZeroOrOne(BinaryExpression, ConstantExpression, Expression)` | 2 |
| via | `LogarithmSimplificationAddNumber` | `MultiplicationWithNegate(BinaryExpression, Expression, UnaryExpression)` | 2 |
| consumed | `MultiplicationWithNegate(BinaryExpression, Expression, UnaryExpression)` | `LogarithmSimplificationAddNumber` | 2 |
| consumed | `MultiplicationWithZeroOrOne(BinaryExpression, ConstantExpression, Expression)` | `SubstractionOfEqualsElements` | 2 |
| consumed | `SubstractionWithNegate(BinaryExpression, Expression, UnaryExpression)` | `DivisionWithNegate(BinaryExpression, Expression, UnaryExpression)` | 2 |
| via | `AdditionOfCos2andSin2Number` | `LogConversionMath` | 2 |
| consumed | `LogConversionMath` | `AdditionOfCos2andSin2Number` | 2 |
| consumed | `SubstractionWithZero(BinaryExpression, Expression, ConstantExpression)` | `AdditionWithZero(BinaryExpression, ConstantExpression, Expression)` | 2 |
| consumed | `MultiplicationWithZeroOrOne(BinaryExpression, ConstantExpression, Expression)` | `AdditionOfConstants` | 2 |
| consumed | `AdditionOfConstants` | `PowerOfZeroOrOne` | 2 |
| consumed | `DivisionOfConstants` | `AdditionWithNegate(BinaryExpression, Expression, UnaryExpression)` | 2 |
| consumed | `SubstractionWithZero(BinaryExpression, Expression, ConstantExpression)` | `DivideWithZero` | 2 |
| consumed | `SubstractionWithAddition` | `DivisionWithNegate(BinaryExpression, UnaryExpression, Expression)` | 2 |
| consumed | `AdditionOfConstants` | `DivisionWithNegate(BinaryExpression, Expression, UnaryExpression)` | 2 |
| consumed | `Multiplication(BinaryExpression, Expression, ConstantExpression)` | `LogConversionMath` | 2 |
| consumed | `DivisionOfDivision(BinaryExpression, BinaryExpression, BinaryExpression)` | `MultiplicationWithNegate(BinaryExpression, Expression, UnaryExpression)` | 2 |
| consumed | `DivisionOfDivision(BinaryExpression, Expression, BinaryExpression)` | `DivideWithZero` | 2 |
| consumed | `MultiplicationOfEqualsElements(BinaryExpression, BinaryExpression, Expression)` | `MultiplicationOfEqualsElements(BinaryExpression, Expression, BinaryExpression)` | 2 |
| consumed | `SubstractionWithNegate(BinaryExpression, UnaryExpression, Expression)` | `DivideWithZeroOrOne` | 2 |
| consumed | `Multiplication(BinaryExpression, Expression, ConstantExpression)` | `SinConversionMath` | 2 |
| consumed | `Multiplication(BinaryExpression, Expression, ConstantExpression)` | `CosConversionMath` | 2 |
| consumed | `MultiplicationOfEqualsElements(BinaryExpression, BinaryExpression, Expression)` | `MultiplicationWithZeroOrOne(BinaryExpression, Expression, ConstantExpression)` | 2 |
| consumed | `DivisionOfDivision(BinaryExpression, BinaryExpression, BinaryExpression)` | `PowerOfZeroOrOne` | 2 |
| consumed | `DivisionOfDivision(BinaryExpression, Expression, BinaryExpression)` | `SubstractionWithZero(BinaryExpression, ConstantExpression, Expression)` | 2 |
| consumed | `AdditionWithZero(BinaryExpression, Expression, ConstantExpression)` | `SubstractionWithZero(BinaryExpression, Expression, ConstantExpression)` | 2 |
| consumed | `DivisionOfDivision(BinaryExpression, BinaryExpression, BinaryExpression)` | `SubstractionOfEqualsElements` | 2 |
| consumed | `AdditionOfConstants` | `Multiplication(BinaryExpression, ConstantExpression, BinaryExpression)` | 2 |
| via | `SubstractionWithNegate(BinaryExpression, UnaryExpression, Expression)` | `SubstractionWithZero(BinaryExpression, ConstantExpression, Expression)` | 2 |
| consumed | `FlattenAdditiveChain` | `AdditionOfConstants` | 2 |
| consumed | `AdditionWithZero(BinaryExpression, Expression, ConstantExpression)` | `MultiplicationWithNegate(BinaryExpression, UnaryExpression, Expression)` | 2 |
| consumed | `AdditionWithZero(BinaryExpression, ConstantExpression, Expression)` | `PowerByZeroOrOne` | 2 |
| consumed | `AdditionWithZero(BinaryExpression, Expression, ConstantExpression)` | `SubstractionWithAddition` | 2 |
| via | `MultiplicationWithNegate(BinaryExpression, UnaryExpression, Expression)` | `MultiplicationOfEqualsElements(BinaryExpression, Expression, BinaryExpression)` | 2 |
| consumed | `MultiplicationOfEqualsElements(BinaryExpression, Expression, BinaryExpression)` | `MultiplicationWithNegate(BinaryExpression, UnaryExpression, Expression)` | 2 |
| consumed | `DivideWithZeroOrOne` | `LogConversionMath` | 2 |
| consumed | `MultiplicationOfEqualsElements(BinaryExpression, BinaryExpression, Expression)` | `FlattenAdditiveChain` | 2 |
| consumed | `DivisionOfConstants` | `AdditionWithZero(BinaryExpression, ConstantExpression, Expression)` | 2 |
| consumed | `AdditionOfConstants` | `AdditionWithNegate(BinaryExpression, UnaryExpression, Expression)` | 2 |
| consumed | `SubstractionOfConstants` | `PowerOfZeroOrOne` | 2 |
| via | `FlattenAdditiveChain` | `Multiplication(BinaryExpression, ConstantExpression, BinaryExpression)` | 2 |
| consumed | `Multiplication(BinaryExpression, ConstantExpression, BinaryExpression)` | `FlattenAdditiveChain` | 2 |
| consumed | `DivisionOfDivision(BinaryExpression, BinaryExpression, Expression)` | `MultiplicationOfEqualsElements(BinaryExpression, Expression, BinaryExpression)` | 2 |
| consumed | `MultiplicationOfEqualsElements(BinaryExpression, Expression, BinaryExpression)` | `AdditionOfEqualsElements` | 2 |
| consumed | `MultiplicationWithNegate(BinaryExpression, UnaryExpression, Expression)` | `MultiplicationWithNegate(BinaryExpression, Expression, UnaryExpression)` | 2 |
| consumed | `DivisionOfConstants` | `AdditionWithZero(BinaryExpression, Expression, ConstantExpression)` | 2 |
| consumed | `Multiplication(BinaryExpression, Expression, ConstantExpression)` | `DivideWithZero` | 2 |
| consumed | `SubstractionWithAddition` | `LogConversionMath` | 2 |
| consumed | `PowerByZeroOrOne` | `DivisionOfDivision(BinaryExpression, BinaryExpression, Expression)` | 2 |
| consumed | `MultiplicationWithZeroOrOne(BinaryExpression, Expression, ConstantExpression)` | `PowerByZeroOrOne` | 2 |
| consumed | `Multiplication(BinaryExpression, Expression, ConstantExpression)` | `SubstractionWithNegate(BinaryExpression, Expression, UnaryExpression)` | 2 |
| consumed | `Multiplication(BinaryExpression, Expression, ConstantExpression)` | `SubstractionWithZero(BinaryExpression, Expression, ConstantExpression)` | 2 |
| via | `DivisionOfDivision(BinaryExpression, BinaryExpression, BinaryExpression)` | `Multiplication(BinaryExpression, BinaryExpression, BinaryExpression)` | 2 |
| consumed | `Multiplication(BinaryExpression, BinaryExpression, BinaryExpression)` | `DivisionOfDivision(BinaryExpression, BinaryExpression, BinaryExpression)` | 2 |
| consumed | `DivisionWithNegate(BinaryExpression, UnaryExpression, Expression)` | `SubstractionWithNegate(BinaryExpression, UnaryExpression, Expression)` | 2 |
| consumed | `SubstractionWithNegate(BinaryExpression, UnaryExpression, Expression)` | `MultiplicationWithNegate(BinaryExpression, Expression, UnaryExpression)` | 2 |
| via | `SubstractionWithNegate(BinaryExpression, Expression, UnaryExpression)` | `SubstractionWithZero(BinaryExpression, ConstantExpression, Expression)` | 2 |
| consumed | `DivisionOfDivision(BinaryExpression, BinaryExpression, Expression)` | `MultiplicationWithNegate(BinaryExpression, UnaryExpression, Expression)` | 2 |
| consumed | `AdditionWithZero(BinaryExpression, Expression, ConstantExpression)` | `MultiplicationWithZeroOrOne(BinaryExpression, ConstantExpression, Expression)` | 2 |
| consumed | `DivisionWithNegate(BinaryExpression, Expression, UnaryExpression)` | `Multiplication(BinaryExpression, Expression, ConstantExpression)` | 2 |
| consumed | `SubstractionWithZero(BinaryExpression, Expression, ConstantExpression)` | `Multiplication(BinaryExpression, Expression, ConstantExpression)` | 2 |
| consumed | `PowerOfZeroOrOne` | `DivisionOfConstants` | 2 |
| consumed | `DivisionOfDivision(BinaryExpression, Expression, BinaryExpression)` | `MultiplicationOfEqualsElements(BinaryExpression, BinaryExpression, Expression)` | 2 |
| via | `SubstractionWithNegate(BinaryExpression, Expression, UnaryExpression)` | `AdditionOfEqualsElements` | 2 |
| consumed | `AdditionOfEqualsElements` | `SubstractionWithNegate(BinaryExpression, Expression, UnaryExpression)` | 2 |
| consumed | `MultiplicationWithZeroOrOne(BinaryExpression, Expression, ConstantExpression)` | `AdditionWithZero(BinaryExpression, Expression, ConstantExpression)` | 2 |
| consumed | `DivisionWithNegate(BinaryExpression, Expression, UnaryExpression)` | `DivideWithZeroOrOne` | 2 |
| consumed | `PowerOfConstants` | `DivideWithZeroOrOne` | 2 |
| consumed | `SubstractionWithAddition` | `DivideWithZero` | 2 |
| consumed | `SubstractionWithAddition` | `MultiplicationWithZeroOrOne(BinaryExpression, ConstantExpression, Expression)` | 2 |
| consumed | `PowerOfConstants` | `Multiplication(BinaryExpression, Expression, ConstantExpression)` | 2 |
| via | `MultiplicationWithNegate(BinaryExpression, UnaryExpression, Expression)` | `SubstractionWithZero(BinaryExpression, ConstantExpression, Expression)` | 2 |
| via | `MultiplicationWithNegate(BinaryExpression, UnaryExpression, Expression)` | `AdditionWithNegate(BinaryExpression, Expression, UnaryExpression)` | 2 |
| consumed | `DivisionOfDivision(BinaryExpression, Expression, BinaryExpression)` | `SubstractionOfEqualsElements` | 2 |
| via | `SubstractionOfEqualsElements` | `AdditionOfEqualsElements` | 2 |
| consumed | `DivisionOfDivision(BinaryExpression, BinaryExpression, Expression)` | `SubstractionOfEqualsElements` | 2 |
| consumed | `MultiplicationWithZeroOrOne(BinaryExpression, Expression, ConstantExpression)` | `DivisionOfDivision(BinaryExpression, BinaryExpression, Expression)` | 2 |
| via | `SubstractionWithNegate(BinaryExpression, Expression, UnaryExpression)` | `AdditionWithNegate(BinaryExpression, Expression, UnaryExpression)` | 2 |
| consumed | `DivisionOfDivision(BinaryExpression, BinaryExpression, Expression)` | `SubstractionWithZero(BinaryExpression, Expression, ConstantExpression)` | 2 |
| via | `DivisionOfCosAndSinNumber` | `LogConversionMath` | 2 |
| consumed | `LogConversionMath` | `DivisionOfCosAndSinNumber` | 2 |
| consumed | `MultiplicationWithZeroOrOne(BinaryExpression, Expression, ConstantExpression)` | `DivisionOfDivision(BinaryExpression, Expression, BinaryExpression)` | 1 |
| via | `DivisionOfDivision(BinaryExpression, BinaryExpression, Expression)` | `DivisionOfDivision(BinaryExpression, Expression, BinaryExpression)` | 1 |
| via | `LogarithmSimplificationSubstractNumber` | `DivisionOfDivision(BinaryExpression, BinaryExpression, BinaryExpression)` | 1 |
| consumed | `DivisionOfDivision(BinaryExpression, BinaryExpression, BinaryExpression)` | `LogarithmSimplificationSubstractNumber` | 1 |
| consumed | `PowerOfConstants` | `PowerByZeroOrOne` | 1 |
| consumed | `PowerByZeroOrOne` | `DivisionOfDivision(BinaryExpression, Expression, BinaryExpression)` | 1 |
| consumed | `SubstractionWithZero(BinaryExpression, ConstantExpression, Expression)` | `MultiplicationWithNegate(BinaryExpression, Expression, UnaryExpression)` | 1 |
| via | `LogarithmSimplificationAddNumber` | `MultiplicationOfEqualsElements(BinaryExpression, BinaryExpression, Expression)` | 1 |
| consumed | `MultiplicationOfEqualsElements(BinaryExpression, BinaryExpression, Expression)` | `LogarithmSimplificationAddNumber` | 1 |
| consumed | `SubstractionWithNegate(BinaryExpression, UnaryExpression, Expression)` | `Multiplication(BinaryExpression, Expression, ConstantExpression)` | 1 |
| via | `MultiplicationWithNegate(BinaryExpression, UnaryExpression, Expression)` | `MultiplicationOfEqualsElements(BinaryExpression, BinaryExpression, Expression)` | 1 |
| consumed | `MultiplicationOfEqualsElements(BinaryExpression, BinaryExpression, Expression)` | `MultiplicationWithNegate(BinaryExpression, UnaryExpression, Expression)` | 1 |
| consumed | `MultiplicationOfConstants` | `AdditionWithZero(BinaryExpression, Expression, ConstantExpression)` | 1 |
| consumed | `AdditionOfEqualsElements` | `LogConversionMath` | 1 |
| consumed | `SubstractionWithAddition` | `MultiplicationOfConstants` | 1 |
| consumed | `LogarithmSimplificationSubstractNumber` | `LogConversionMath` | 1 |
| via | `LogarithmSimplificationSubstractNumber` | `LogConversionMath` | 1 |
| via | `SubstractionOfEqualsElements` | `TanConversionMath` | 1 |
| consumed | `MultiplicationOfEqualsElements(BinaryExpression, BinaryExpression, Expression)` | `Multiplication(BinaryExpression, Expression, ConstantExpression)` | 1 |
| consumed | `PowerOfZeroOrOne` | `SubstractionWithAddition` | 1 |
| consumed | `SubstractionWithAddition` | `PowerOfZeroOrOne` | 1 |
| consumed | `MultiplicationWithNegate(BinaryExpression, UnaryExpression, Expression)` | `DivisionWithNegate(BinaryExpression, Expression, UnaryExpression)` | 1 |
| consumed | `SubstractionOfConstants` | `DivisionWithNegate(BinaryExpression, Expression, UnaryExpression)` | 1 |
| consumed | `DivideWithZero` | `AdditionOfConstants` | 1 |
| consumed | `Multiplication(BinaryExpression, ConstantExpression, BinaryExpression)` | `AdditionOfEqualsElements` | 1 |
| consumed | `SubstractionWithZero(BinaryExpression, Expression, ConstantExpression)` | `Multiplication(BinaryExpression, ConstantExpression, BinaryExpression)` | 1 |
| consumed | `SubstractionWithZero(BinaryExpression, ConstantExpression, Expression)` | `SubstractionWithZero(BinaryExpression, ConstantExpression, Expression)` | 1 |
| consumed | `LogarithmSimplificationSubstractNumber` | `SinConversionMath` | 1 |
| consumed | `LogarithmSimplificationSubstractNumber` | `CosConversionMath` | 1 |
| consumed | `LogConversionMath` | `CosConversionMath` | 1 |
| consumed | `LogConversionMath` | `SinConversionMath` | 1 |
| consumed | `DivideWithZero` | `AdditionWithZero(BinaryExpression, ConstantExpression, Expression)` | 1 |
| consumed | `AdditionOfConstants` | `SubstractionWithNegate(BinaryExpression, Expression, UnaryExpression)` | 1 |
| consumed | `DivisionOfDivision(BinaryExpression, BinaryExpression, Expression)` | `SubstractionWithNegate(BinaryExpression, UnaryExpression, Expression)` | 1 |
| consumed | `DivisionOfDivision(BinaryExpression, BinaryExpression, BinaryExpression)` | `SubstractionWithZero(BinaryExpression, Expression, ConstantExpression)` | 1 |
| consumed | `MultiplicationWithNegate(BinaryExpression, UnaryExpression, Expression)` | `MultiplicationWithZeroOrOne(BinaryExpression, ConstantExpression, Expression)` | 1 |
| consumed | `AdditionWithZero(BinaryExpression, ConstantExpression, Expression)` | `SubstractionWithNegate(BinaryExpression, Expression, UnaryExpression)` | 1 |
| consumed | `MultiplicationWithNegate(BinaryExpression, Expression, UnaryExpression)` | `MultiplicationWithNegate(BinaryExpression, Expression, UnaryExpression)` | 1 |
| consumed | `SubstractionWithZero(BinaryExpression, Expression, ConstantExpression)` | `SubstractionWithZero(BinaryExpression, Expression, ConstantExpression)` | 1 |
| consumed | `PowerOfConstants` | `SinConversionMath` | 1 |
| consumed | `PowerOfConstants` | `CosConversionMath` | 1 |
| consumed | `SubstractionWithZero(BinaryExpression, ConstantExpression, Expression)` | `SinConversionMath` | 1 |
| consumed | `SubstractionWithZero(BinaryExpression, ConstantExpression, Expression)` | `CosConversionMath` | 1 |
| consumed | `SubstractionWithNegate(BinaryExpression, UnaryExpression, Expression)` | `AdditionWithNegate(BinaryExpression, UnaryExpression, Expression)` | 1 |
| consumed | `DivisionWithNegate(BinaryExpression, Expression, UnaryExpression)` | `MultiplicationWithZeroOrOne(BinaryExpression, Expression, ConstantExpression)` | 1 |
| consumed | `SubstractionWithZero(BinaryExpression, Expression, ConstantExpression)` | `DivideWithZeroOrOne` | 1 |
| consumed | `Multiplication(BinaryExpression, ConstantExpression, BinaryExpression)` | `MultiplicationWithZeroOrOne(BinaryExpression, Expression, ConstantExpression)` | 1 |
| consumed | `SubstractionWithZero(BinaryExpression, ConstantExpression, Expression)` | `AdditionWithZero(BinaryExpression, Expression, ConstantExpression)` | 1 |
| consumed | `AdditionWithZero(BinaryExpression, Expression, ConstantExpression)` | `SubstractionWithNegate(BinaryExpression, UnaryExpression, Expression)` | 1 |
| consumed | `DivisionOfDivision(BinaryExpression, BinaryExpression, BinaryExpression)` | `MultiplicationOfEqualsElements(BinaryExpression, Expression, BinaryExpression)` | 1 |
| consumed | `DivideWithZeroOrOne` | `SinConversionMath` | 1 |
| consumed | `DivideWithZeroOrOne` | `CosConversionMath` | 1 |
| consumed | `MultiplicationOfConstants` | `SubstractionWithNegate(BinaryExpression, Expression, UnaryExpression)` | 1 |
| via | `SubstractionWithNegate(BinaryExpression, UnaryExpression, Expression)` | `AdditionWithNegate(BinaryExpression, UnaryExpression, Expression)` | 1 |
| consumed | `Multiplication(BinaryExpression, Expression, ConstantExpression)` | `SubstractionOfEqualsElements` | 1 |
| consumed | `MultiplicationOfConstants` | `SubstractionOfEqualsElements` | 1 |
| consumed | `MultiplicationWithNegate(BinaryExpression, Expression, UnaryExpression)` | `DivideWithZeroOrOne` | 1 |
| consumed | `AdditionOfEqualsElements` | `MultiplicationOfEqualsElements(BinaryExpression, BinaryExpression, Expression)` | 1 |
| consumed | `LogarithmSimplificationSubstractNumber` | `PowerOfZeroOrOne` | 1 |
| consumed | `AdditionWithZero(BinaryExpression, ConstantExpression, Expression)` | `SinConversionMath` | 1 |
| consumed | `AdditionWithZero(BinaryExpression, ConstantExpression, Expression)` | `CosConversionMath` | 1 |
| consumed | `LogarithmSimplificationAddNumber` | `SubstractionWithZero(BinaryExpression, Expression, ConstantExpression)` | 1 |
| consumed | `AdditionWithNegate(BinaryExpression, Expression, UnaryExpression)` | `Multiplication(BinaryExpression, Expression, ConstantExpression)` | 1 |
| consumed | `AdditionWithZero(BinaryExpression, ConstantExpression, Expression)` | `SubstractionWithZero(BinaryExpression, ConstantExpression, Expression)` | 1 |
| consumed | `SubstractionWithNegate(BinaryExpression, UnaryExpression, Expression)` | `DivisionWithNegate(BinaryExpression, UnaryExpression, Expression)` | 1 |
| consumed | `MultiplicationWithZeroOrOne(BinaryExpression, Expression, ConstantExpression)` | `SubstractionWithZero(BinaryExpression, ConstantExpression, Expression)` | 1 |
| consumed | `MultiplicationOfConstants` | `Multiplication(BinaryExpression, ConstantExpression, BinaryExpression)` | 1 |
| consumed | `DivisionWithNegate(BinaryExpression, UnaryExpression, Expression)` | `LogConversionMath` | 1 |
| consumed | `MultiplicationOfConstants` | `AdditionWithNegate(BinaryExpression, Expression, UnaryExpression)` | 1 |
| consumed | `Multiplication(BinaryExpression, Expression, ConstantExpression)` | `AdditionWithNegate(BinaryExpression, Expression, UnaryExpression)` | 1 |
| consumed | `MultiplicationOfEqualsElements(BinaryExpression, BinaryExpression, Expression)` | `Multiplication(BinaryExpression, BinaryExpression, BinaryExpression)` | 1 |
| consumed | `PowerOfZeroOrOne` | `SubstractionWithZero(BinaryExpression, Expression, ConstantExpression)` | 1 |
| via | `PowerByZeroOrOne` | `DivisionWithNegate(BinaryExpression, Expression, UnaryExpression)` | 1 |
| consumed | `DivisionOfDivision(BinaryExpression, Expression, BinaryExpression)` | `SubstractionWithZero(BinaryExpression, Expression, ConstantExpression)` | 1 |
| consumed | `MultiplicationWithNegate(BinaryExpression, Expression, UnaryExpression)` | `MultiplicationWithNegate(BinaryExpression, UnaryExpression, Expression)` | 1 |
| consumed | `DivisionOfDivision(BinaryExpression, BinaryExpression, BinaryExpression)` | `MultiplicationWithNegate(BinaryExpression, UnaryExpression, Expression)` | 1 |
| consumed | `MultiplicationWithNegate(BinaryExpression, UnaryExpression, Expression)` | `SubstractionWithNegate(BinaryExpression, Expression, UnaryExpression)` | 1 |
| consumed | `PowerOfZeroOrOne` | `MultiplicationWithZeroOrOne(BinaryExpression, Expression, ConstantExpression)` | 1 |
| consumed | `SubstractionWithZero(BinaryExpression, ConstantExpression, Expression)` | `DivisionWithNegate(BinaryExpression, UnaryExpression, Expression)` | 1 |
| via | `LogarithmSimplificationSubstractNumber` | `DivisionWithNegate(BinaryExpression, UnaryExpression, Expression)` | 1 |
| consumed | `DivisionWithNegate(BinaryExpression, UnaryExpression, Expression)` | `LogarithmSimplificationSubstractNumber` | 1 |
| consumed | `MultiplicationOfEqualsElements(BinaryExpression, BinaryExpression, Expression)` | `SubstractionWithZero(BinaryExpression, Expression, ConstantExpression)` | 1 |
| consumed | `PowerOfConstants` | `SubstractionWithZero(BinaryExpression, Expression, ConstantExpression)` | 1 |
| consumed | `SubstractionWithAddition` | `MultiplicationOfEqualsElements(BinaryExpression, Expression, BinaryExpression)` | 1 |
| consumed | `AdditionWithZero(BinaryExpression, Expression, ConstantExpression)` | `MultiplicationWithZeroOrOne(BinaryExpression, Expression, ConstantExpression)` | 1 |
| consumed | `Multiplication(BinaryExpression, ConstantExpression, BinaryExpression)` | `DivideWithZeroOrOne` | 1 |
| consumed | `SubstractionOfConstants` | `MultiplicationWithNegate(BinaryExpression, Expression, UnaryExpression)` | 1 |
| consumed | `SubstractionWithNegate(BinaryExpression, Expression, UnaryExpression)` | `MultiplicationWithNegate(BinaryExpression, UnaryExpression, Expression)` | 1 |
| consumed | `DivisionWithNegate(BinaryExpression, UnaryExpression, Expression)` | `AdditionWithZero(BinaryExpression, Expression, ConstantExpression)` | 1 |
| consumed | `Multiplication(BinaryExpression, Expression, ConstantExpression)` | `SubstractionWithNegate(BinaryExpression, UnaryExpression, Expression)` | 1 |
| consumed | `DivisionOfDivision(BinaryExpression, BinaryExpression, Expression)` | `AdditionWithZero(BinaryExpression, ConstantExpression, Expression)` | 1 |
| consumed | `MultiplicationOfConstants` | `DivisionWithNegate(BinaryExpression, Expression, UnaryExpression)` | 1 |
| consumed | `MultiplicationWithNegate(BinaryExpression, Expression, UnaryExpression)` | `DivisionWithNegate(BinaryExpression, UnaryExpression, Expression)` | 1 |
| consumed | `SubstractionOfConstants` | `SubstractionOfEqualsElements` | 1 |
| consumed | `MultiplicationOfEqualsElements(BinaryExpression, BinaryExpression, Expression)` | `SubstractionOfEqualsElements` | 1 |
| consumed | `SubstractionOfEqualsElements` | `MultiplicationOfEqualsElements(BinaryExpression, Expression, BinaryExpression)` | 1 |
| consumed | `AdditionOfEqualsElements` | `MultiplicationOfEqualsElements(BinaryExpression, Expression, BinaryExpression)` | 1 |
| consumed | `Multiplication(BinaryExpression, Expression, ConstantExpression)` | `PowerOfZeroOrOne` | 1 |
| consumed | `Multiplication(BinaryExpression, Expression, ConstantExpression)` | `AdditionWithZero(BinaryExpression, ConstantExpression, Expression)` | 1 |
| consumed | `DivisionOfDivision(BinaryExpression, BinaryExpression, Expression)` | `SinConversionMath` | 1 |
| consumed | `DivisionOfDivision(BinaryExpression, BinaryExpression, Expression)` | `CosConversionMath` | 1 |
| consumed | `SubstractionWithAddition` | `DivisionWithNegate(BinaryExpression, Expression, UnaryExpression)` | 1 |
| consumed | `PowerOfZeroOrOne` | `DivideWithZeroOrOne` | 1 |
| consumed | `DivisionOfDivision(BinaryExpression, Expression, BinaryExpression)` | `AdditionWithNegate(BinaryExpression, UnaryExpression, Expression)` | 1 |
| consumed | `DivisionWithNegate(BinaryExpression, UnaryExpression, Expression)` | `MultiplicationWithZeroOrOne(BinaryExpression, Expression, ConstantExpression)` | 1 |
| consumed | `DivisionWithNegate(BinaryExpression, UnaryExpression, Expression)` | `SubstractionWithNegate(BinaryExpression, Expression, UnaryExpression)` | 1 |
| consumed | `SubstractionWithNegate(BinaryExpression, Expression, UnaryExpression)` | `MultiplicationWithZeroOrOne(BinaryExpression, Expression, ConstantExpression)` | 1 |
| consumed | `AdditionOfConstants` | `AdditionWithNegate(BinaryExpression, Expression, UnaryExpression)` | 1 |
| consumed | `DivisionOfDivision(BinaryExpression, Expression, BinaryExpression)` | `MultiplicationWithNegate(BinaryExpression, UnaryExpression, Expression)` | 1 |
| consumed | `Multiplication(BinaryExpression, Expression, ConstantExpression)` | `MultiplicationWithNegate(BinaryExpression, Expression, UnaryExpression)` | 1 |
| consumed | `AdditionOfConstants` | `SubstractionWithNegate(BinaryExpression, UnaryExpression, Expression)` | 1 |
| consumed | `SubstractionWithNegate(BinaryExpression, Expression, UnaryExpression)` | `MultiplicationOfEqualsElements(BinaryExpression, Expression, BinaryExpression)` | 1 |
| consumed | `MultiplicationOfEqualsElements(BinaryExpression, Expression, BinaryExpression)` | `AdditionWithNegate(BinaryExpression, UnaryExpression, Expression)` | 1 |
| via | `AdditionWithZero(BinaryExpression, Expression, ConstantExpression)` | `LogConversionMath` | 1 |
| consumed | `SubstractionWithZero(BinaryExpression, Expression, ConstantExpression)` | `PowerByZeroOrOne` | 1 |
| consumed | `DivisionOfConstants` | `SubstractionWithNegate(BinaryExpression, Expression, UnaryExpression)` | 1 |
| consumed | `SubstractionWithNegate(BinaryExpression, UnaryExpression, Expression)` | `DivideWithZero` | 1 |
| consumed | `PowerOfZeroOrOne` | `MultiplicationOfConstants` | 1 |
| consumed | `Multiplication(BinaryExpression, Expression, ConstantExpression)` | `PowerByZeroOrOne` | 1 |
| consumed | `MultiplicationOfConstants` | `SubstractionWithNegate(BinaryExpression, UnaryExpression, Expression)` | 1 |
| consumed | `PowerOfZeroOrOne` | `MultiplicationWithZeroOrOne(BinaryExpression, ConstantExpression, Expression)` | 1 |
| consumed | `PowerOfConstants` | `DivisionWithNegate(BinaryExpression, Expression, UnaryExpression)` | 1 |
| consumed | `SubstractionWithZero(BinaryExpression, ConstantExpression, Expression)` | `DivideWithZeroOrOne` | 1 |
| consumed | `MultiplicationWithZeroOrOne(BinaryExpression, ConstantExpression, Expression)` | `SinConversionMath` | 1 |
| consumed | `MultiplicationWithZeroOrOne(BinaryExpression, ConstantExpression, Expression)` | `CosConversionMath` | 1 |
| via | `LogarithmSimplificationAddNumber` | `Multiplication(BinaryExpression, ConstantExpression, BinaryExpression)` | 1 |
| consumed | `Multiplication(BinaryExpression, ConstantExpression, BinaryExpression)` | `LogarithmSimplificationAddNumber` | 1 |
| via | `DivisionOfDivision(BinaryExpression, BinaryExpression, Expression)` | `MultiplicationOfEqualsElements(BinaryExpression, Expression, BinaryExpression)` | 1 |
| consumed | `MultiplicationOfEqualsElements(BinaryExpression, Expression, BinaryExpression)` | `DivisionOfDivision(BinaryExpression, BinaryExpression, Expression)` | 1 |
| consumed | `SubstractionWithNegate(BinaryExpression, UnaryExpression, Expression)` | `MultiplicationWithZeroOrOne(BinaryExpression, ConstantExpression, Expression)` | 1 |
| consumed | `SubstractionWithZero(BinaryExpression, Expression, ConstantExpression)` | `SubstractionWithNegate(BinaryExpression, UnaryExpression, Expression)` | 1 |
| consumed | `SubstractionWithAddition` | `PowerOfConstants` | 1 |
| consumed | `AdditionWithZero(BinaryExpression, Expression, ConstantExpression)` | `Multiplication(BinaryExpression, Expression, ConstantExpression)` | 1 |
| consumed | `PowerByZeroOrOne` | `MultiplicationWithZeroOrOne(BinaryExpression, Expression, ConstantExpression)` | 1 |
| consumed | `DivideWithZero` | `LogConversionMath` | 1 |
| consumed | `SubstractionOfEqualsElements` | `MultiplicationOfConstants` | 1 |
| consumed | `LogarithmSimplificationAddNumber` | `Multiplication(BinaryExpression, Expression, ConstantExpression)` | 1 |
| consumed | `SubstractionOfConstants` | `AdditionWithNegate(BinaryExpression, UnaryExpression, Expression)` | 1 |
| consumed | `SubstractionWithZero(BinaryExpression, Expression, ConstantExpression)` | `SubstractionWithNegate(BinaryExpression, Expression, UnaryExpression)` | 1 |
| consumed | `DivisionWithNegate(BinaryExpression, Expression, UnaryExpression)` | `AdditionWithNegate(BinaryExpression, UnaryExpression, Expression)` | 1 |
| consumed | `AdditionWithZero(BinaryExpression, ConstantExpression, Expression)` | `SubstractionWithNegate(BinaryExpression, UnaryExpression, Expression)` | 1 |
| consumed | `DivisionWithNegate(BinaryExpression, UnaryExpression, Expression)` | `PowerByZeroOrOne` | 1 |
| consumed | `DivisionOfDivision(BinaryExpression, BinaryExpression, Expression)` | `AdditionWithZero(BinaryExpression, Expression, ConstantExpression)` | 1 |
| consumed | `DivisionOfDivision(BinaryExpression, BinaryExpression, BinaryExpression)` | `SubstractionWithZero(BinaryExpression, ConstantExpression, Expression)` | 1 |
| consumed | `DivisionOfDivision(BinaryExpression, BinaryExpression, Expression)` | `MultiplicationWithZeroOrOne(BinaryExpression, ConstantExpression, Expression)` | 1 |
| via | `MultiplicationWithNegate(BinaryExpression, Expression, UnaryExpression)` | `MultiplicationOfEqualsElements(BinaryExpression, BinaryExpression, Expression)` | 1 |
| consumed | `MultiplicationOfEqualsElements(BinaryExpression, BinaryExpression, Expression)` | `MultiplicationWithNegate(BinaryExpression, Expression, UnaryExpression)` | 1 |
| consumed | `MultiplicationOfEqualsElements(BinaryExpression, Expression, BinaryExpression)` | `MultiplicationOfEqualsElements(BinaryExpression, Expression, BinaryExpression)` | 1 |
| consumed | `SubstractionOfConstants` | `DivideWithZero` | 1 |
| via | `DivisionOfDivision(BinaryExpression, Expression, BinaryExpression)` | `LogConversionMath` | 1 |
| consumed | `DivideWithZero` | `PowerByZeroOrOne` | 1 |
| consumed | `AdditionOfConstants` | `AdditionWithZero(BinaryExpression, ConstantExpression, Expression)` | 1 |
| consumed | `AdditionWithZero(BinaryExpression, ConstantExpression, Expression)` | `SubstractionWithZero(BinaryExpression, Expression, ConstantExpression)` | 1 |
| consumed | `SubstractionWithAddition` | `SubstractionOfConstants` | 1 |
| consumed | `DivisionWithNegate(BinaryExpression, Expression, UnaryExpression)` | `AdditionWithNegate(BinaryExpression, Expression, UnaryExpression)` | 1 |
| consumed | `MultiplicationOfEqualsElements(BinaryExpression, Expression, BinaryExpression)` | `MultiplicationWithZeroOrOne(BinaryExpression, ConstantExpression, Expression)` | 1 |
| consumed | `SubstractionWithZero(BinaryExpression, ConstantExpression, Expression)` | `MultiplicationOfEqualsElements(BinaryExpression, BinaryExpression, Expression)` | 1 |
| consumed | `PowerByZeroOrOne` | `DivisionOfDivision(BinaryExpression, BinaryExpression, BinaryExpression)` | 1 |
| via | `DivisionOfDivision(BinaryExpression, BinaryExpression, Expression)` | `MultiplicationWithZeroOrOne(BinaryExpression, ConstantExpression, Expression)` | 1 |
| consumed | `MultiplicationWithZeroOrOne(BinaryExpression, ConstantExpression, Expression)` | `DivisionOfDivision(BinaryExpression, BinaryExpression, Expression)` | 1 |
| consumed | `PowerOfZeroOrOne` | `LogConversionMath` | 1 |
| consumed | `DivideWithZeroOrOne` | `SubstractionWithZero(BinaryExpression, ConstantExpression, Expression)` | 1 |
| consumed | `LogarithmSimplificationAddNumber` | `LogConversionMath` | 1 |
| via | `LogarithmSimplificationAddNumber` | `LogConversionMath` | 1 |
| consumed | `DivideWithZero` | `SinConversionMath` | 1 |
| consumed | `DivideWithZero` | `CosConversionMath` | 1 |
| consumed | `DivisionOfDivision(BinaryExpression, BinaryExpression, BinaryExpression)` | `SinConversionMath` | 1 |
| consumed | `DivisionOfDivision(BinaryExpression, BinaryExpression, BinaryExpression)` | `CosConversionMath` | 1 |
| consumed | `AdditionOfConstants` | `DivisionWithNegate(BinaryExpression, UnaryExpression, Expression)` | 1 |
| consumed | `DivisionOfConstants` | `AdditionWithNegate(BinaryExpression, UnaryExpression, Expression)` | 1 |
| via | `MultiplicationWithNegate(BinaryExpression, UnaryExpression, Expression)` | `LogConversionMath` | 1 |
| consumed | `AdditionWithZero(BinaryExpression, ConstantExpression, Expression)` | `PowerOfZeroOrOne` | 1 |
| consumed | `MultiplicationOfEqualsElements(BinaryExpression, Expression, BinaryExpression)` | `DivideWithZero` | 1 |
| consumed | `DivisionWithNegate(BinaryExpression, UnaryExpression, Expression)` | `Multiplication(BinaryExpression, Expression, ConstantExpression)` | 1 |
| consumed | `SubstractionOfConstants` | `AdditionWithNegate(BinaryExpression, Expression, UnaryExpression)` | 1 |
| via | `PowerByZeroOrOne` | `LogConversionMath` | 1 |
| consumed | `LogarithmSimplificationAddNumber` | `PowerByZeroOrOne` | 1 |
| consumed | `LogConversionMath` | `PowerByZeroOrOne` | 1 |
| via | `AdditionOfEqualsElements` | `DivideWithZeroOrOne` | 1 |
| consumed | `DivideWithZeroOrOne` | `AdditionWithNegate(BinaryExpression, Expression, UnaryExpression)` | 1 |
| consumed | `PowerOfZeroOrOne` | `SubstractionWithNegate(BinaryExpression, Expression, UnaryExpression)` | 1 |
| consumed | `AdditionWithZero(BinaryExpression, ConstantExpression, Expression)` | `DivideWithZeroOrOne` | 1 |
| consumed | `AdditionWithZero(BinaryExpression, Expression, ConstantExpression)` | `DivideWithZeroOrOne` | 1 |
| consumed | `MultiplicationOfConstants` | `DivisionWithNegate(BinaryExpression, UnaryExpression, Expression)` | 1 |
| via | `DivisionWithNegate(BinaryExpression, Expression, UnaryExpression)` | `LogConversionMath` | 1 |
| consumed | `LogarithmSimplificationSubstractNumber` | `DivisionWithNegate(BinaryExpression, Expression, UnaryExpression)` | 1 |
| consumed | `AdditionWithZero(BinaryExpression, Expression, ConstantExpression)` | `PowerOfZeroOrOne` | 1 |
| consumed | `LogarithmSimplificationAddNumber` | `SinConversionMath` | 1 |
| consumed | `LogarithmSimplificationAddNumber` | `CosConversionMath` | 1 |
| consumed | `AdditionWithZero(BinaryExpression, Expression, ConstantExpression)` | `MultiplicationOfEqualsElements(BinaryExpression, Expression, Expression)` | 1 |
| consumed | `LogarithmSimplificationAddNumber` | `PowerOfZeroOrOne` | 1 |
| consumed | `MultiplicationWithNegate(BinaryExpression, Expression, UnaryExpression)` | `MultiplicationWithZeroOrOne(BinaryExpression, ConstantExpression, Expression)` | 1 |
| consumed | `AdditionOfConstants` | `AdditionWithZero(BinaryExpression, Expression, ConstantExpression)` | 1 |

### Dynamic re-entry graph (via)

| Component | Size | Members |
|---:|---:|---|
| 1 | 20 | `AdditionOfEqualsElements`, `AdditionWithNegate(BinaryExpression, Expression, UnaryExpression)`, `AdditionWithNegate(BinaryExpression, UnaryExpression, Expression)`, `DivisionOfDivision(BinaryExpression, BinaryExpression, BinaryExpression)`, `DivisionOfDivision(BinaryExpression, BinaryExpression, Expression)`, `DivisionOfDivision(BinaryExpression, Expression, BinaryExpression)`, `DivisionWithNegate(BinaryExpression, Expression, UnaryExpression)`, `DivisionWithNegate(BinaryExpression, UnaryExpression, Expression)`, `FlattenAdditiveChain`, `Multiplication(BinaryExpression, BinaryExpression, BinaryExpression)`, `Multiplication(BinaryExpression, Expression, ConstantExpression)`, `MultiplicationOfEqualsElements(BinaryExpression, BinaryExpression, Expression)`, `MultiplicationOfEqualsElements(BinaryExpression, Expression, BinaryExpression)`, `MultiplicationOfEqualsElements(BinaryExpression, Expression, Expression)`, `MultiplicationWithNegate(BinaryExpression, Expression, UnaryExpression)`, `PowerByZeroOrOne`, `SubstractionOfEqualsElements`, `SubstractionWithAddition`, `SubstractionWithNegate(BinaryExpression, UnaryExpression, Expression)`, `SubstractionWithZero(BinaryExpression, ConstantExpression, Expression)` |

### Dynamic graph (via and consumed)

| Component | Size | Members |
|---:|---:|---|
| 1 | 44 | `AdditionOfConstants`, `AdditionOfCos2andSin2Number`, `AdditionOfEqualsElements`, `AdditionWithNegate(BinaryExpression, Expression, UnaryExpression)`, `AdditionWithNegate(BinaryExpression, UnaryExpression, Expression)`, `AdditionWithZero(BinaryExpression, ConstantExpression, Expression)`, `AdditionWithZero(BinaryExpression, Expression, ConstantExpression)`, `CosConversionMath`, `DivideWithZero`, `DivideWithZeroOrOne`, `DivisionOfConstants`, `DivisionOfCosAndSinNumber`, `DivisionOfDivision(BinaryExpression, BinaryExpression, BinaryExpression)`, `DivisionOfDivision(BinaryExpression, BinaryExpression, Expression)`, `DivisionOfDivision(BinaryExpression, Expression, BinaryExpression)`, `DivisionWithNegate(BinaryExpression, Expression, UnaryExpression)`, `DivisionWithNegate(BinaryExpression, UnaryExpression, Expression)`, `FlattenAdditiveChain`, `LogConversionMath`, `LogarithmSimplificationAddNumber`, `LogarithmSimplificationSubstractNumber`, `Multiplication(BinaryExpression, BinaryExpression, BinaryExpression)`, `Multiplication(BinaryExpression, ConstantExpression, BinaryExpression)`, `Multiplication(BinaryExpression, Expression, ConstantExpression)`, `MultiplicationOfConstants`, `MultiplicationOfEqualsElements(BinaryExpression, BinaryExpression, Expression)`, `MultiplicationOfEqualsElements(BinaryExpression, Expression, BinaryExpression)`, `MultiplicationOfEqualsElements(BinaryExpression, Expression, Expression)`, `MultiplicationWithNegate(BinaryExpression, Expression, UnaryExpression)`, `MultiplicationWithNegate(BinaryExpression, UnaryExpression, Expression)`, `MultiplicationWithZeroOrOne(BinaryExpression, ConstantExpression, Expression)`, `MultiplicationWithZeroOrOne(BinaryExpression, Expression, ConstantExpression)`, `PowerByZeroOrOne`, `PowerOfConstants`, `PowerOfZeroOrOne`, `SinConversionMath`, `SubstractionOfConstants`, `SubstractionOfEqualsElements`, `SubstractionWithAddition`, `SubstractionWithNegate(BinaryExpression, Expression, UnaryExpression)`, `SubstractionWithNegate(BinaryExpression, UnaryExpression, Expression)`, `SubstractionWithSubstraction`, `SubstractionWithZero(BinaryExpression, ConstantExpression, Expression)`, `SubstractionWithZero(BinaryExpression, Expression, ConstantExpression)` |
