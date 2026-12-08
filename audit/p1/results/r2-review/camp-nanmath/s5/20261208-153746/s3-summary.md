# S3 identity matrix

Classes over every assignment of the domain values (`ieee`: a NaN or an infinity on one side with moderate inputs; `extreme`: a difference with an extreme input; `rounding`: relative difference at most 1e-6; `signedZero`: +0 against -0).

| Identity | Type | Simplified | Assignments | Differences |
|---|---|---|---:|---|
| `x * 0` | double | `0` | 256 | extreme 48 (x=NaN,y=0: NaN vs 0); signedZero 64 (x=-0,y=0: -0 vs 0) |
| `x * 0` | float | `0f` | 169 | extreme 39 (x=NaN,y=0: NaN vs 0); signedZero 39 (x=-0,y=0: -0 vs 0) |
| `x * 0` | int | `0` | 100 | none |
| `x * 0` | long | `0` | 64 | none |
| `x * 0` | decimal | `0m` | 121 | none |
| `x * 0` | int? | `x * 0` | 49 | none |
| `0 / x` | double | `0` | 256 | extreme 32 (x=0,y=1E+300: NaN vs 0); ieee 16 (x=0,y=0: NaN vs 0); signedZero 64 (x=-1,y=0: -0 vs 0) |
| `0 / x` | float | `0f` | 169 | extreme 23 (x=0,y=3E+38: NaN vs 0); ieee 16 (x=0,y=0: NaN vs 0); signedZero 39 (x=-1,y=0: -0 vs 0) |
| `0 / x` | int | `0 / x` | 100 | none |
| `0 / x` | long | `0 / x` | 64 | none |
| `0 / x` | decimal | `0m / x` | 121 | none |
| `0 / x` | int? | `0 / x` | 49 | none |
| `x / x` | double | `x / x` | 256 | none |
| `x / x` | float | `x / x` | 169 | none |
| `x / x` | int | `x / x` | 100 | none |
| `x / x` | long | `x / x` | 64 | none |
| `x / x` | decimal | `x / x` | 121 | none |
| `x / x` | int? | `x / x` | 49 | none |
| `x - x` | double | `0` | 256 | extreme 48 (x=NaN,y=0: NaN vs 0) |
| `x - x` | float | `0f` | 169 | extreme 39 (x=NaN,y=0: NaN vs 0) |
| `x - x` | int | `0` | 100 | none |
| `x - x` | long | `0` | 64 | none |
| `x - x` | decimal | `0m` | 121 | none |
| `x - x` | int? | `x - x` | 49 | none |
| `x / -1` | double | `-x` | 256 | none |
| `x / -1` | float | `-x` | 169 | none |
| `x / -1` | int | `x / -1` | 100 | none |
| `x / -1` | long | `x / -1` | 64 | none |
| `x / -1` | decimal | `-x` | 121 | none |
| `x / -1` | int? | `x / -1` | 49 | none |
| `x * -1` | double | `-x` | 256 | none |
| `x * -1` | float | `-x` | 169 | none |
| `x * -1` | int | `-x` | 100 | none |
| `x * -1` | long | `-x` | 64 | none |
| `x * -1` | decimal | `-x` | 121 | none |
| `x * -1` | int? | `x * -1` | 49 | none |
| `x + 0` | double | `x` | 256 | signedZero 16 (x=-0,y=0: 0 vs -0) |
| `x + 0` | float | `x` | 169 | signedZero 13 (x=-0,y=0: 0 vs -0) |
| `x + 0` | int | `x` | 100 | none |
| `x + 0` | long | `x` | 64 | none |
| `x + 0` | decimal | `x` | 121 | none |
| `x + 0` | int? | `x + 0` | 49 | none |
| `x / 1` | double | `x` | 256 | none |
| `x / 1` | float | `x` | 169 | none |
| `x / 1` | int | `x` | 100 | none |
| `x / 1` | long | `x` | 64 | none |
| `x / 1` | decimal | `x` | 121 | none |
| `x / 1` | int? | `x / 1` | 49 | none |
| `-(-x)` | double | `x` | 256 | none |
| `-(-x)` | float | `x` | 169 | none |
| `-(-x)` | int | `x` | 100 | none |
| `-(-x)` | long | `x` | 64 | none |
| `-(-x)` | decimal | `x` | 121 | none |
| `-(-x)` | int? | `-(-x)` | 49 | none |
| `x - (-y)` | double | `x + y` | 256 | none |
| `x - (-y)` | float | `x + y` | 169 | none |
| `x - (-y)` | int | `x + y` | 100 | none |
| `x - (-y)` | long | `x + y` | 64 | none |
| `x - (-y)` | decimal | `x + y` | 121 | none |
| `x - (-y)` | int? | `x - (-y)` | 49 | none |
| `2*x - 2*x` | double | `0` | 256 | extreme 64 (x=NaN,y=0: NaN vs 0) |
| `2*x - 2*x` | float | `0f` | 169 | extreme 52 (x=3E+38,y=0: NaN vs 0) |
| `2*x - 2*x` | int | `0` | 100 | none |
| `2*x - 2*x` | long | `0` | 64 | none |
| `2*x - 2*x` | decimal | `(2m * x) - (2m * x)` | 121 | none |
| `2*x - 2*x` | int? | `(2 * x) - (2 * x)` | 49 | none |
| `x*y + x*z` | double | `x * (y + z)` | 256 | extreme 10 (x=Infinity,y=0: NaN vs Infinity); rounding 2 (x=5E-324,y=0.5: 5E-324 vs 1E-323); signedZero 7 (x=0,y=-3: 0 vs -0) |
| `x*y + x*z` | float | `x * (y + z)` | 169 | extreme 8 (x=Infinity,y=0: NaN vs Infinity); rounding 1 (x=1E-45,y=0.5: 1E-45 vs 3E-45); signedZero 5 (x=0,y=-3: 0 vs -0) |
| `x*y + x*z` | int | `x * (y + z)` | 100 | none |
| `x*y + x*z` | long | `x * (y + z)` | 64 | none |
| `x*y + x*z` | decimal | `(x * y) + (x * z)` | 121 | none |
| `x*y + x*z` | int? | `(x * y) + (x * z)` | 49 | none |
| `(x / y) / z` | double | `x / (y * z)` | 256 | none |
| `(x / y) / z` | float | `x / (y * z)` | 169 | none |
| `(x / y) / z` | int | `(x / y) / z` | 100 | none |
| `(x / y) / z` | long | `(x / y) / z` | 64 | none |
| `(x / y) / z` | decimal | `(x / y) / z` | 121 | none |
| `(x / y) / z` | int? | `(x / y) / z` | 49 | none |
| `x / (y / z)` | double | `(x * z) / y` | 256 | none |
| `x / (y / z)` | float | `(x * z) / y` | 169 | none |
| `x / (y / z)` | int | `x / (y / z)` | 100 | none |
| `x / (y / z)` | long | `x / (y / z)` | 64 | none |
| `x / (y / z)` | decimal | `x / (y / z)` | 121 | none |
| `x / (y / z)` | int? | `x / (y / z)` | 49 | none |
| `(x / y) / (z / x)` | double | `(x ** 2) / (y * z)` | 256 | extreme 12 (x=1E+300,y=1E+300: 9.999999999999999E+299 vs Infinity); rounding 5 (x=2,y=1.7976931348623157E+308: 2.2250738585072014E-308 vs 2.225073858507202E-308) |
| `(x / y) / (z / x)` | float | `(x * x) / (y * z)` | 169 | extreme 3 (x=3E+38,y=3E+38: 3.0000002E+38 vs Infinity); rounding 10 (x=2,y=3E+38: 1.3333332E-38 vs 1.3333334E-38) |
| `(x / y) / (z / x)` | int | `(x / y) / (z / x)` | 100 | none |
| `(x / y) / (z / x)` | long | `(x / y) / (z / x)` | 64 | none |
| `(x / y) / (z / x)` | decimal | `(x / y) / (z / x)` | 121 | none |
| `(x / y) / (z / x)` | int? | `(x / y) / (z / x)` | 49 | none |
| `x / (1 / x)` | double | `x ** 2` | 256 | none |
| `x / (1 / x)` | float | `x * x` | 169 | rounding 13 (x=7,y=0: 48.999996 vs 49) |
| `x / (1 / x)` | int | `x / (1 / x)` | 100 | none |
| `x / (1 / x)` | long | `x / (1 / x)` | 64 | none |
| `x / (1 / x)` | decimal | `x / (1m / x)` | 121 | none |
| `x / (1 / x)` | int? | `x / (1 / x)` | 49 | none |
| `x ^ 0` | double | `1` | 256 | none |
| `0 ^ x` | double | `0` | 256 | VALUE 16 (x=0,y=0: 1 vs 0); extreme 80 (x=0,y=1E+300: 1 vs 0); ieee 16 (x=-1,y=0: Infinity vs 0) |
| `1 ^ x` | double | `1` | 256 | none |
| `x ^ -1` | double | `1 / x` | 256 | none |
| `x ^ -2` | double | `1 / (x ** 2)` | 256 | none |
| `x^2 * x^3` | double | `x ** 5` | 256 | none |
| `x * x` | double | `x ** 2` | 256 | none |
| `(x^y)^2` | double | `(x ** y) ** 2` | 256 | none |
| `x^y + z^2` | double | `(z ** 2) + (x ** y)` | 256 | none |
| `log(x) + log(y)` | double | `Double.Log(x * y)` | 256 | extreme 30 (x=0,y=-1E+300: NaN vs -Infinity); ieee 12 (x=0,y=-1: NaN vs -Infinity); rounding 10 (x=2,y=1E+300: 691.4686750787736 vs 691.4686750787737) |
| `log(x) - log(y)` | double | `Double.Log(x / y)` | 256 | extreme 55 (x=0,y=-1E+300: NaN vs -Infinity); ieee 14 (x=0,y=-1: NaN vs -Infinity); rounding 7 (x=1,y=7: -1.9459101490553132 vs -1.9459101490553135) |
| `log10(x) + log10(y)` | double | `Double.Log10(x * y)` | 256 | extreme 30 (x=0,y=-1E+300: NaN vs -Infinity); ieee 12 (x=0,y=-1: NaN vs -Infinity); rounding 12 (x=2,y=5E-324: -323.00518534745186 vs -323.0051853474518) |
| `sin(x)^2 + cos(x)^2` | double | `1` | 256 | extreme 48 (x=NaN,y=0: NaN vs 1); rounding 32 (x=-3,y=0: 0.9999999999999999 vs 1) |
| `sin(x) / cos(x)` | double | `Double.Tan(x)` | 256 | rounding 64 (x=1,y=0: 1.557407724654902 vs 1.5574077246549023) |
| `cos(x) / sin(x)` | double | `1 / Double.Tan(x)` | 256 | rounding 64 (x=1,y=0: 0.6420926159343308 vs 0.6420926159343306) |
| `cos(x) * tan(x)` | double | `Double.Sin(x)` | 256 | rounding 64 (x=1,y=0: 0.8414709848078966 vs 0.8414709848078965) |
| `sin(x) / tan(x)` | double | `Double.Cos(x)` | 256 | extreme 16 (x=0,y=1E+300: NaN vs 1); ieee 16 (x=0,y=0: NaN vs 1); rounding 64 (x=1,y=0: 0.5403023058681397 vs 0.5403023058681398) |
| `Round(x, 2)` | double | `Double.Round(x, 2)` | 256 | none |
