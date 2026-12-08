# Differential campaign

Seeds 0..3999, types double, float, int, long, decimal, int?, uint, 26 assignments per seed. Worst class per seed:

| Type | same | rounding | signedZero | ieee | extreme | VALUE | EXC-ADDED | EXC-REMOVED | EXC-CHANGED | SIMPLIFY-THROWS-LIKE-SOURCE | SIMPLIFY-THROWS | COMPILE-FAIL | TYPE-CHANGED | LINQ | refusal |
|---|---:|---:|---:|---:|---:|---:|---:|---:|---:|---:|---:|---:|---:|---:|---:|
| decimal | 554 | 0 | 0 | 0 | 0 | 0 | 0 | 13 | 4 | 0 | 0 | 0 | 0 | 0 | 0 |
| double | 348 | 26 | 12 | 0 | 185 | 1 | 0 | 0 | 0 | 0 | 0 | 0 | 0 | 0 | 0 |
| float | 301 | 32 | 17 | 2 | 220 | 0 | 0 | 0 | 0 | 0 | 0 | 0 | 0 | 0 | 0 |
| int | 559 | 0 | 0 | 0 | 0 | 0 | 0 | 13 | 0 | 0 | 0 | 0 | 0 | 0 | 0 |
| int? | 571 | 0 | 0 | 0 | 0 | 0 | 0 | 0 | 0 | 0 | 0 | 0 | 0 | 0 | 0 |
| long | 567 | 0 | 0 | 0 | 0 | 0 | 0 | 4 | 0 | 0 | 0 | 0 | 0 | 0 | 0 |
| uint | 560 | 0 | 0 | 0 | 0 | 0 | 0 | 11 | 0 | 0 | 0 | 0 | 0 | 0 | 0 |

| Anomaly signature | Seeds |
|---|---:|
| `uint\|EXC-REMOVED\|(2, 4294967295, 0): DivideByZeroException vs 0` | 7 |
| `int\|EXC-REMOVED\|(-1, -2, 3): DivideByZeroException vs 0` | 2 |
| `double\|VALUE\|(-1, 0, 0.5): 1 vs 0` | 1 |
| `int\|EXC-REMOVED\|(0, 3, 2147483647): DivideByZeroException vs -2` | 1 |
| `int\|EXC-REMOVED\|(-2147483648, 0, 46341): DivideByZeroException vs 0` | 1 |
| `uint\|EXC-REMOVED\|(1, 0, 0): DivideByZeroException vs 0` | 1 |
| `decimal\|EXC-REMOVED\|(0.5, -79228162514264337593543950335, 0): DivideByZeroException vs 0` | 1 |
| `int\|EXC-REMOVED\|(7, -1, -2147483648): DivideByZeroException vs 0` | 1 |
| `int\|EXC-REMOVED\|(0, 0, -2147483648): DivideByZeroException vs 0` | 1 |
| `decimal\|EXC-REMOVED\|(0, -1, 79228162514264337593543950335): DivideByZeroException vs 0` | 1 |
| `decimal\|EXC-REMOVED\|(-79228162514264337593543950335, 1, -79228162514264337593543950335): OverflowException vs 0.0` | 1 |
| `decimal\|EXC-REMOVED\|(-1, 0.5, -3): DivideByZeroException vs 0` | 1 |
| `uint\|EXC-REMOVED\|(7, 7, 4294967295): DivideByZeroException vs 0` | 1 |
| `decimal\|EXC-CHANGED\|(0.5, 79228162514264337593543950335, 79228162514264337593543950335): OverflowException vs DivideByZeroException` | 1 |
| `decimal\|EXC-REMOVED\|(-3, 1, -79228162514264337593543950335): OverflowException vs 79228162514264337593543950326` | 1 |
| `decimal\|EXC-REMOVED\|(79228162514264337593543950335, 1.00, 7): OverflowException vs 0` | 1 |
| `decimal\|EXC-REMOVED\|(-79228162514264337593543950335, -79228162514264337593543950335, -79228162514264337593543950335): OverflowException vs 0` | 1 |
| `uint\|EXC-REMOVED\|(4294967295, 0, 1): DivideByZeroException vs 0` | 1 |
| `int\|EXC-REMOVED\|(2, 0, 1): DivideByZeroException vs 0` | 1 |
| `long\|EXC-REMOVED\|(-3, 0, -1): DivideByZeroException vs 0` | 1 |
| `long\|EXC-REMOVED\|(-3, 0, 2): DivideByZeroException vs 0` | 1 |
| `decimal\|EXC-CHANGED\|(-3, 0, -79228162514264337593543950335): OverflowException vs DivideByZeroException` | 1 |
| `int\|EXC-REMOVED\|(46341, 0, 7): DivideByZeroException vs 0` | 1 |
| `int\|EXC-REMOVED\|(-1, -2, 3): DivideByZeroException vs -2` | 1 |
| `decimal\|EXC-CHANGED\|(-79228162514264337593543950335, 1.00, 0): DivideByZeroException vs OverflowException` | 1 |
| `decimal\|EXC-REMOVED\|(-1, 1.00, -79228162514264337593543950335): OverflowException vs -8.00` | 1 |
| `int\|EXC-REMOVED\|(-1, -2, 3): DivideByZeroException vs 12` | 1 |
| `decimal\|EXC-REMOVED\|(2, -79228162514264337593543950335, 7): OverflowException vs 0` | 1 |
| `int\|EXC-REMOVED\|(-2, 2, -1): DivideByZeroException vs 0` | 1 |
| `decimal\|EXC-REMOVED\|(-79228162514264337593543950335, 1, 0): DivideByZeroException vs 0` | 1 |
| `decimal\|EXC-REMOVED\|(1, 79228162514264337593543950335, 0.5): OverflowException vs 0` | 1 |
| `decimal\|EXC-REMOVED\|(2, 1, 0): DivideByZeroException vs 0.0` | 1 |
| `long\|EXC-REMOVED\|(0, -9223372036854775808, 2): DivideByZeroException vs 0` | 1 |
| `decimal\|EXC-CHANGED\|(1.00, 0, 79228162514264337593543950335): OverflowException vs DivideByZeroException` | 1 |
| `uint\|EXC-REMOVED\|(0, 2, 1): DivideByZeroException vs 4294967175` | 1 |
| `long\|EXC-REMOVED\|(0, 0, -1): DivideByZeroException vs 0` | 1 |
| `decimal\|EXC-REMOVED\|(0, 1.00, 2): DivideByZeroException vs 1.0` | 1 |
| `int\|EXC-REMOVED\|(46341, -1, 0): DivideByZeroException vs 0` | 1 |
| `int\|EXC-REMOVED\|(1, 0, 0): DivideByZeroException vs 0` | 1 |
