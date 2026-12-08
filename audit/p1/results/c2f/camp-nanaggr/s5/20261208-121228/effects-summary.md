# Observable-effect campaign

Seeds 0..3999 (2671 trees rewritten by the simplifier).

| Class | Seeds |
|---|---:|
| VALUE | 1 |
| nan-absorbed | 10 |
| nan:as expected | 11 |
| oracle:as expected | 19 |
| same | 3989 |

User code run by the simplification itself:

| Scenario | Observed | As expected |
|---|---|---|
| throwing Equals is not called by a simplification | no exception: 2 * ((0 - Math.Truncate((<ThrowingEquals> as Nullable`1) ?? 1)) + Math.Truncate((<ThrowingEquals> as Nullable`1) ?? 1)) | yes |
| throwing Equals propagates from the public comparer | ThrowingEqualsException | yes |
| unstable Equals terminates | 2 * ((0 - Math.Truncate((<UnstableEquals> as Nullable`1) ?? 1)) + Math.Truncate((<UnstableEquals> as Nullable`1) ?? 1)) | yes |
| user calls deterministic across calls |  /  | yes |
| same opaque value cancels (2c - 2c) | 0 calls= | yes |
