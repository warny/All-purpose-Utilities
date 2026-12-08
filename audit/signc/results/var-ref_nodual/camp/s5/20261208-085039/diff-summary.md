# Differential campaign

Seeds 0..3999, types double, float, int, long, decimal, int?, uint, 26 assignments per seed. Worst class per seed:

| Type | same | rounding | signedZero | ieee | extreme | VALUE | EXC-ADDED | EXC-REMOVED | EXC-CHANGED | SIMPLIFY-THROWS-LIKE-SOURCE | SIMPLIFY-THROWS | COMPILE-FAIL | TYPE-CHANGED | LINQ | refusal |
|---|---:|---:|---:|---:|---:|---:|---:|---:|---:|---:|---:|---:|---:|---:|---:|
| decimal | 571 | 0 | 0 | 0 | 0 | 0 | 0 | 0 | 0 | 0 | 0 | 0 | 0 | 0 | 0 |
| double | 348 | 26 | 12 | 0 | 185 | 1 | 0 | 0 | 0 | 0 | 0 | 0 | 0 | 0 | 0 |
| float | 302 | 32 | 16 | 2 | 220 | 0 | 0 | 0 | 0 | 0 | 0 | 0 | 0 | 0 | 0 |
| int | 572 | 0 | 0 | 0 | 0 | 0 | 0 | 0 | 0 | 0 | 0 | 0 | 0 | 0 | 0 |
| int? | 571 | 0 | 0 | 0 | 0 | 0 | 0 | 0 | 0 | 0 | 0 | 0 | 0 | 0 | 0 |
| long | 571 | 0 | 0 | 0 | 0 | 0 | 0 | 0 | 0 | 0 | 0 | 0 | 0 | 0 | 0 |
| uint | 571 | 0 | 0 | 0 | 0 | 0 | 0 | 0 | 0 | 0 | 0 | 0 | 0 | 0 | 0 |

| Anomaly signature | Seeds |
|---|---:|
| `double\|VALUE\|(-1, 0, 0.5): 1 vs 0` | 1 |
