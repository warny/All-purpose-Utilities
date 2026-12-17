# Differential campaign

Seeds 0..3999, types double, float, int, long, decimal, int?, uint, 26 assignments per seed. Worst class per seed:

| Type | same | rounding | signedZero | ieee | extreme | VALUE | EXC-ADDED | EXC-REMOVED | EXC-CHANGED | SIMPLIFY-THROWS-LIKE-SOURCE | SIMPLIFY-THROWS | COMPILE-FAIL | TYPE-CHANGED | LINQ | refusal |
|---|---:|---:|---:|---:|---:|---:|---:|---:|---:|---:|---:|---:|---:|---:|---:|
| decimal | 571 | 0 | 0 | 0 | 0 | 0 | 0 | 0 | 0 | 0 | 0 | 0 | 0 | 0 | 0 |
| double | 302 | 28 | 11 | 0 | 230 | 1 | 0 | 0 | 0 | 0 | 0 | 0 | 0 | 0 | 0 |
| float | 300 | 32 | 17 | 2 | 221 | 0 | 0 | 0 | 0 | 0 | 0 | 0 | 0 | 0 | 0 |
| int | 572 | 0 | 0 | 0 | 0 | 0 | 0 | 0 | 0 | 0 | 0 | 0 | 0 | 0 | 0 |
| int? | 571 | 0 | 0 | 0 | 0 | 0 | 0 | 0 | 0 | 0 | 0 | 0 | 0 | 0 | 0 |
| long | 571 | 0 | 0 | 0 | 0 | 0 | 0 | 0 | 0 | 0 | 0 | 0 | 0 | 0 | 0 |
| uint | 571 | 0 | 0 | 0 | 0 | 0 | 0 | 0 | 0 | 0 | 0 | 0 | 0 | 0 | 0 |

| Anomaly signature | Seeds |
|---|---:|
| `double\|VALUE\|(-1, 0, 0.5): 1 vs 0` | 1 |
