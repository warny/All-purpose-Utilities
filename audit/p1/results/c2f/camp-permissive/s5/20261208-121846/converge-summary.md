# Convergence campaign

Cases: 70860, at most 8 public passes, strict structural comparison.

`fixed@k`: the k-th pass output is a fixed point (`fixed@0`: the source already was; `fixed@1`: one pass is idempotent on these inputs).

| Category | Cases |
|---|---:|
| cycle:period2 | 47 |
| cycle:period3 | 6 |
| error@1 | 2 |
| fixed@0 | 2901 |
| fixed@1 | 67809 |
| fixed@2 | 94 |
| fixed@3 | 1 |

Residue shapes in the first-pass output of the cases that are not a fixed point after one pass:

| Residue | Cases |
|---|---:|
| / ±1 | 57 |
| -(product) | 4 |
| * ±1 | 1 |
| nested division | 1 |

Rules applied by the second pass of those cases (what the first pass left to do):

| Rule | Applications |
|---|---:|
| FlattenAdditiveChain | 2340 |
| AdditionWithNegate(BinaryExpression, UnaryExpression, Expression) | 841 |
| SubstractionWithZero(BinaryExpression, ConstantExpression, Expression) | 608 |
| SqrtConversionMath | 563 |
| SinConversionMath | 210 |
| LogConversionMath | 155 |
| CosConversionMath | 82 |
| AdditionWithNegate(BinaryExpression, Expression, UnaryExpression) | 77 |
| DivideWithZeroOrOne | 57 |
| MultiplicationOfEqualsElements(BinaryExpression, Expression, Expression) | 17 |
| AdditionOfEqualsElements | 14 |
| TanConversionMath | 13 |
| AdditionOfConstants | 12 |
| SubstractionOfEqualsElements | 8 |
| MultiplicationOfConstants | 1 |
| MultiplicationWithZeroOrOne(BinaryExpression, ConstantExpression, Expression) | 1 |
| SubstractionWithAddition | 1 |
| SubstractionWithNegate(BinaryExpression, UnaryExpression, Expression) | 1 |

Per template (corpus level 1 and generated): one pass suffices / two passes / more / no fixed point or cycle or error:

| Template | 1 | 2 | >2 | none |
|---|---:|---:|---:|---:|
| `((a - b) - c) - d` | 10000 | 0 | 0 | 0 |
| `(1-y) / (1/y)` | 10 | 0 | 0 | 0 |
| `(a * b) * c` | 994 | 6 | 0 | 0 |
| `(a * b) / c` | 1000 | 0 | 0 | 0 |
| `(a + b) - c` | 1000 | 0 | 0 | 0 |
| `(a - b) - c` | 1000 | 0 | 0 | 0 |
| `(a / 1) / b` | 100 | 0 | 0 | 0 |
| `(a / b) * c` | 1000 | 0 | 0 | 0 |
| `(a / b) / (c / d)` | 9964 | 36 | 0 | 0 |
| `(a / b) / c` | 1000 | 0 | 0 | 0 |
| `(a ^ b) ^ c` | 1000 | 0 | 0 | 0 |
| `(x^a)^b` | 1000 | 0 | 0 | 0 |
| `0 / x` | 10 | 0 | 0 | 0 |
| `0 ^ x` | 10 | 0 | 0 | 0 |
| `10*y - 10` | 10 | 0 | 0 | 0 |
| `a * (b * c)` | 1000 | 0 | 0 | 0 |
| `a * (b + c)` | 1000 | 0 | 0 | 0 |
| `a * (b - c)` | 1000 | 0 | 0 | 0 |
| `a * (b / c)` | 1000 | 0 | 0 | 0 |
| `a * b` | 100 | 0 | 0 | 0 |
| `a + (b - c)` | 1000 | 0 | 0 | 0 |
| `a + b` | 100 | 0 | 0 | 0 |
| `a - (b - (c - d))` | 10000 | 0 | 0 | 0 |
| `a - (b - c)` | 1000 | 0 | 0 | 0 |
| `a - b` | 100 | 0 | 0 | 0 |
| `a / (1 / b)` | 100 | 0 | 0 | 0 |
| `a / (b / 1)` | 100 | 0 | 0 | 0 |
| `a / (b / c)` | 1000 | 0 | 0 | 0 |
| `a / b` | 100 | 0 | 0 | 0 |
| `a ^ -1` | 10 | 0 | 0 | 0 |
| `a ^ -2` | 10 | 0 | 0 | 0 |
| `a*x + (1-a)*x` | 100 | 0 | 0 | 0 |
| `a*x + b*x` | 1000 | 0 | 0 | 0 |
| `a*x - b*x` | 1000 | 0 | 0 | 0 |
| `a^b + c^d` | 9991 | 9 | 0 | 0 |
| `c*(a - b)` | 1000 | 0 | 0 | 0 |
| `family:B` | 5 | 0 | 0 | 0 |
| `family:F` | 5 | 0 | 0 | 0 |
| `family:Gm` | 5 | 0 | 0 | 0 |
| `family:H` | 5 | 0 | 0 | 0 |
| `family:Lmul` | 5 | 0 | 0 | 0 |
| `family:Lmullong` | 5 | 0 | 0 | 0 |
| `family:Lsub` | 5 | 0 | 0 | 0 |
| `family:Rsub` | 5 | 0 | 0 | 0 |
| `family:altsign` | 5 | 0 | 0 | 0 |
| `family:bal` | 5 | 0 | 0 | 0 |
| `family:bfalt` | 5 | 0 | 0 | 0 |
| `family:bfcalls` | 5 | 0 | 0 | 0 |
| `family:bfdag` | 5 | 0 | 0 | 0 |
| `family:bfgroup` | 5 | 0 | 0 | 0 |
| `family:bfnone` | 5 | 0 | 0 | 0 |
| `family:bfquot` | 5 | 0 | 0 | 0 |
| `family:bfquotcoef` | 5 | 0 | 0 | 0 |
| `family:bfsum` | 5 | 0 | 0 | 0 |
| `family:bfsumcoef` | 5 | 0 | 0 | 0 |
| `family:constabs` | 5 | 0 | 0 | 0 |
| `family:dagfactor` | 5 | 0 | 0 | 0 |
| `family:div` | 5 | 0 | 0 | 0 |
| `family:dualfactored` | 5 | 0 | 0 | 0 |
| `family:dualinv` | 5 | 0 | 0 | 0 |
| `family:dualmix` | 5 | 0 | 0 | 0 |
| `family:dualnocoef` | 5 | 0 | 0 | 0 |
| `family:dualquot` | 5 | 0 | 0 | 0 |
| `family:dualshared` | 5 | 0 | 0 | 0 |
| `family:dualsubneg` | 5 | 0 | 0 | 0 |
| `family:dualsubpos` | 5 | 0 | 0 | 0 |
| `family:e` | 5 | 0 | 0 | 0 |
| `family:f3big` | 5 | 0 | 0 | 0 |
| `family:f3cancel` | 5 | 0 | 0 | 0 |
| `family:f3ctrl` | 5 | 0 | 0 | 0 |
| `family:f3dag` | 5 | 0 | 0 | 0 |
| `family:f3nomatch` | 5 | 0 | 0 | 0 |
| `family:f3pair` | 5 | 0 | 0 | 0 |
| `family:f3partial` | 5 | 0 | 0 | 0 |
| `family:f3shared` | 5 | 0 | 0 | 0 |
| `family:g` | 5 | 0 | 0 | 0 |
| `family:horner` | 5 | 0 | 0 | 0 |
| `family:k` | 5 | 0 | 0 | 0 |
| `family:knfneg` | 5 | 0 | 0 | 0 |
| `family:knfopp` | 5 | 0 | 0 | 0 |
| `family:knfpos` | 5 | 0 | 0 | 0 |
| `family:knfsharedsum` | 5 | 0 | 0 | 0 |
| `family:m4calls` | 5 | 0 | 0 | 0 |
| `family:m4dag` | 5 | 0 | 0 | 0 |
| `family:m4middle` | 5 | 0 | 0 | 0 |
| `family:m4none` | 5 | 0 | 0 | 0 |
| `family:m4segments` | 5 | 0 | 0 | 0 |
| `family:m4suffix` | 5 | 0 | 0 | 0 |
| `family:mdag` | 5 | 0 | 0 | 0 |
| `family:mdag2` | 5 | 0 | 0 | 0 |
| `family:mdagcustom` | 5 | 0 | 0 | 0 |
| `family:mdagieee` | 5 | 0 | 0 | 0 |
| `family:mdaglong` | 4 | 0 | 0 | 1 |
| `family:mdaglongtree` | 4 | 0 | 0 | 1 |
| `family:mdagm4` | 5 | 0 | 0 | 0 |
| `family:mdagmix` | 5 | 0 | 0 | 0 |
| `family:mdagnan` | 5 | 0 | 0 | 0 |
| `family:mdagnone` | 5 | 0 | 0 | 0 |
| `family:mdagopaque` | 5 | 0 | 0 | 0 |
| `family:mdagq` | 5 | 0 | 0 | 0 |
| `family:mdagtree` | 5 | 0 | 0 | 0 |
| `family:mixsign` | 5 | 0 | 0 | 0 |
| `family:n` | 5 | 0 | 0 | 0 |
| `family:nanabs` | 5 | 0 | 0 | 0 |
| `family:nanpow` | 5 | 0 | 0 | 0 |
| `family:neg` | 5 | 0 | 0 | 0 |
| `family:negadd` | 5 | 0 | 0 | 0 |
| `family:negcall` | 5 | 0 | 0 | 0 |
| `family:negcoef` | 5 | 0 | 0 | 0 |
| `family:negdag` | 5 | 0 | 0 | 0 |
| `family:negdiv` | 5 | 0 | 0 | 0 |
| `family:negmul` | 5 | 0 | 0 | 0 |
| `family:negprod` | 5 | 0 | 0 | 0 |
| `family:negprodsum` | 5 | 0 | 0 | 0 |
| `family:negsum` | 5 | 0 | 0 | 0 |
| `family:o` | 5 | 0 | 0 | 0 |
| `family:p` | 5 | 0 | 0 | 0 |
| `family:p1alt` | 5 | 0 | 0 | 0 |
| `family:p1diffmag` | 5 | 0 | 0 | 0 |
| `family:p1extra` | 4 | 1 | 0 | 0 |
| `family:p1flat` | 5 | 0 | 0 | 0 |
| `family:p1mixsum` | 5 | 0 | 0 | 0 |
| `family:p1nocoef` | 5 | 0 | 0 | 0 |
| `family:p1pair` | 5 | 0 | 0 | 0 |
| `family:p1shared` | 5 | 0 | 0 | 0 |
| `family:plus0` | 5 | 0 | 0 | 0 |
| `family:pow` | 5 | 0 | 0 | 0 |
| `family:pow1` | 5 | 0 | 0 | 0 |
| `family:r` | 5 | 0 | 0 | 0 |
| `family:refusedfac` | 5 | 0 | 0 | 0 |
| `family:refusednone` | 5 | 0 | 0 | 0 |
| `family:scalt` | 5 | 0 | 0 | 0 |
| `family:scfactneg` | 5 | 0 | 0 | 0 |
| `family:scmixsum` | 5 | 0 | 0 | 0 |
| `family:scneg` | 5 | 0 | 0 | 0 |
| `family:scnest` | 5 | 0 | 0 | 0 |
| `family:scnocoef` | 5 | 0 | 0 | 0 |
| `family:scshared` | 5 | 0 | 0 | 0 |
| `family:sharedneg` | 5 | 0 | 0 | 0 |
| `family:subdiv` | 5 | 0 | 0 | 0 |
| `family:subdivB` | 5 | 0 | 0 | 0 |
| `family:subdivBF` | 5 | 0 | 0 | 0 |
| `family:subdivBM` | 1 | 0 | 0 | 4 |
| `family:subdivD` | 5 | 0 | 0 | 0 |
| `family:subdivL` | 5 | 0 | 0 | 0 |
| `family:subdivM` | 1 | 0 | 0 | 4 |
| `family:subdivR` | 1 | 0 | 0 | 4 |
| `family:subdivRD` | 1 | 0 | 0 | 4 |
| `family:subdivRF` | 1 | 0 | 0 | 4 |
| `family:subneg` | 5 | 0 | 0 | 0 |
| `family:tailquot` | 5 | 0 | 0 | 0 |
| `family:z` | 5 | 0 | 0 | 0 |
| `family:zerominus` | 5 | 0 | 0 | 0 |
| `family:zeroplus` | 5 | 0 | 0 | 0 |
| `log(x) + log(y)` | 100 | 0 | 0 | 0 |
| `log(x) - log(y)` | 100 | 0 | 0 | 0 |
| `sin(x) / cos(x)` | 10 | 0 | 0 | 0 |
| `sin(x)^2 + cos(x)^2` | 10 | 0 | 0 | 0 |
| `x * 0` | 10 | 0 | 0 | 0 |
| `x - (y + z)` | 1000 | 0 | 0 | 0 |
| `x - (y - z)` | 1000 | 0 | 0 | 0 |
| `x - x` | 10 | 0 | 0 | 0 |
| `x - y - z` | 1000 | 0 | 0 | 0 |
| `x / (1/x)` | 10 | 0 | 0 | 0 |
| `x / -1` | 10 | 0 | 0 | 0 |
| `x / x` | 10 | 0 | 0 | 0 |
| `x ^ 0` | 10 | 0 | 0 | 0 |
| `x^2 * x^3` | 10 | 0 | 0 | 0 |
| `x^y + x^2` | 100 | 0 | 0 | 0 |
| `y - 1` | 10 | 0 | 0 | 0 |
| `y - 2` | 10 | 0 | 0 | 0 |
