# Canonicalization campaign

| Term set | Combination | Binding | Trees | Distinct forms | Comparer-unequal pairs | Hash mismatches | Unstable forms | Example forms |
|---|---|---|---:|---:|---:|---:|---:|---|
| {x, y, z} | sum | free | 12 | 6 | 48 | 0 | 0 | `z + (y + x)` ; `y + (z + x)` ; `y + (x + z)` |
| {x, y, z} | sum | lambda | 12 | 1 | 0 | 0 | 0 | `(x, y, z) => x + (y + z)` |
| {x, y, z} | product | free | 12 | 6 | 48 | 0 | 0 | `z * (y * x)` ; `y * (z * x)` ; `y * (x * z)` |
| {x, y, z} | product | lambda | 12 | 1 | 0 | 0 | 0 | `(x, y, z) => x * (y * z)` |
| {x, y, z} | signed | free | 12 | 2 | 0 | 0 | 0 | `(0 - y) + (z + x)` ; `(0 - y) + (x + z)` |
| {x, y, z} | signed | lambda | 12 | 1 | 0 | 0 | 0 | `(x, y, z) => x + ((0 - y) + z)` |
| {2x, 3y, z} | sum | free | 12 | 1 | 0 | 0 | 0 | `z + ((2 * x) + (3 * y))` |
| {2x, 3y, z} | sum | lambda | 12 | 1 | 0 | 0 | 0 | `(x, y, z) => z + ((2 * x) + (3 * y))` |
| {2x, 3y, z} | product | free | 12 | 6 | 48 | 0 | 0 | `6 * (z * (y * x))` ; `6 * (y * (z * x))` ; `6 * (y * (x * z))` |
| {2x, 3y, z} | product | lambda | 12 | 1 | 0 | 0 | 0 | `(x, y, z) => 6 * (x * (y * z))` |
| {2x, 3y, z} | signed | free | 12 | 2 | 32 | 0 | 0 | `z + ((2 * x) + (0 - (3 * y)))` ; `z + ((-3 * y) + (2 * x))` |
| {2x, 3y, z} | signed | lambda | 12 | 2 | 32 | 0 | 0 | `(x, y, z) => z + ((2 * x) + (0 - (3 * y)))` ; `(x, y, z) => z + ((-3 * y) + (2 * x))` |
| {x, sin(y), 2} | sum | free | 12 | 1 | 0 | 0 | 0 | `2 + (x + Double.Sin(y))` |
| {x, sin(y), 2} | sum | lambda | 12 | 1 | 0 | 0 | 0 | `(x, y, z) => 2 + (x + Double.Sin(y))` |
| {x, sin(y), 2} | product | free | 12 | 1 | 0 | 0 | 0 | `2 * (x * Double.Sin(y))` |
| {x, sin(y), 2} | product | lambda | 12 | 1 | 0 | 0 | 0 | `(x, y, z) => 2 * (x * Double.Sin(y))` |
| {x, sin(y), 2} | signed | free | 12 | 1 | 0 | 0 | 0 | `2 + (x + (0 - Double.Sin(y)))` |
| {x, sin(y), 2} | signed | lambda | 12 | 1 | 0 | 0 | 0 | `(x, y, z) => 2 + (x + (0 - Double.Sin(y)))` |
| {x, carrier(opaque), 3y} | sum | free | 12 | 1 | 0 | 0 | 0 | `x + ((3 * y) + Math.Truncate((<CountingOpaque> as Nullable`1) ?? 1))` |
| {x, carrier(opaque), 3y} | sum | lambda | 12 | 1 | 0 | 0 | 0 | `(x, y, z) => x + ((3 * y) + Math.Truncate((<CountingOpaque> as Nullable`1) ?? 1))` |
| {x, carrier(opaque), 3y} | product | free | 12 | 2 | 36 | 0 | 0 | `3 * (y * (x * Math.Truncate((<CountingOpaque> as Nullable`1) ?? 1)))` ; `3 * (x * (y * Math.Truncate((<CountingOpaque> as Nullable`1) ?? 1)))` |
| {x, carrier(opaque), 3y} | product | lambda | 12 | 1 | 0 | 0 | 0 | `(x, y, z) => 3 * (x * (y * Math.Truncate((<CountingOpaque> as Nullable`1) ?? 1)))` |
| {x, carrier(opaque), 3y} | signed | free | 12 | 1 | 0 | 0 | 0 | `x + ((3 * y) + (0 - Math.Truncate((<CountingOpaque> as Nullable`1) ?? 1)))` |
| {x, carrier(opaque), 3y} | signed | lambda | 12 | 1 | 0 | 0 | 0 | `(x, y, z) => x + ((3 * y) + (0 - Math.Truncate((<CountingOpaque> as Nullable`1) ?? 1)))` |
| {x*y, y*z, 2} | sum | free | 12 | 2 | 0 | 0 | 0 | `2 + (y * (z + x))` ; `2 + (y * (x + z))` |
| {x*y, y*z, 2} | sum | lambda | 12 | 1 | 0 | 0 | 0 | `(x, y, z) => 2 + (y * (x + z))` |
| {x*y, y*z, 2} | product | free | 12 | 2 | 36 | 0 | 0 | `2 * (y * (z * (x * y)))` ; `2 * (x * (y * (y * z)))` |
| {x*y, y*z, 2} | product | lambda | 12 | 1 | 0 | 0 | 0 | `(x, y, z) => 2 * (x * (y * (y * z)))` |
| {x*y, y*z, 2} | signed | free | 12 | 1 | 0 | 0 | 0 | `2 + (y * ((0 - z) + x))` |
| {x*y, y*z, 2} | signed | lambda | 12 | 1 | 0 | 0 | 0 | `(x, y, z) => 2 + (y * (x + (0 - z)))` |
| {x, custom(2,y), z} | sum | free | 12 | 6 | 48 | 0 | 0 | `z + ((2 * y) + x)` ; `(2 * y) + (z + x)` ; `(2 * y) + (x + z)` |
| {x, custom(2,y), z} | sum | lambda | 12 | 6 | 47 | 0 | 1 | `(x, y, z) => z + ((2 * y) + x)` ; `(x, y, z) => (2 * y) + (z + x)` ; `(x, y, z) => (2 * y) + (x + z)` |
| {x, custom(2,y), z} | product | free | 12 | 6 | 48 | 0 | 0 | `z * ((2 * y) * x)` ; `(2 * y) * (z * x)` ; `(2 * y) * (x * z)` |
| {x, custom(2,y), z} | product | lambda | 12 | 6 | 47 | 0 | 1 | `(x, y, z) => z * ((2 * y) * x)` ; `(x, y, z) => (2 * y) * (z * x)` ; `(x, y, z) => (2 * y) * (x * z)` |
| {x, custom(2,y), z} | signed | free | 12 | 6 | 48 | 0 | 0 | `z + ((0 - (2 * y)) + x)` ; `(0 - (2 * y)) + (z + x)` ; `(0 - (2 * y)) + (x + z)` |
| {x, custom(2,y), z} | signed | lambda | 12 | 6 | 47 | 0 | 1 | `(x, y, z) => z + ((0 - (2 * y)) + x)` ; `(x, y, z) => (0 - (2 * y)) + (z + x)` ; `(x, y, z) => (0 - (2 * y)) + (x + z)` |
| {x, Next(), y} | sum | free | 12 | 6 | 48 | 0 | 0 | `y + (EffectLeaves.Next() + x)` ; `EffectLeaves.Next() + (y + x)` ; `EffectLeaves.Next() + (x + y)` |
| {x, Next(), y} | sum | lambda | 12 | 6 | 47 | 0 | 1 | `(x, y, z) => y + (EffectLeaves.Next() + x)` ; `(x, y, z) => EffectLeaves.Next() + (y + x)` ; `(x, y, z) => EffectLeaves.Next() + (x + y)` |
| {x, Next(), y} | product | free | 12 | 6 | 48 | 0 | 0 | `y * (EffectLeaves.Next() * x)` ; `EffectLeaves.Next() * (y * x)` ; `EffectLeaves.Next() * (x * y)` |
| {x, Next(), y} | product | lambda | 12 | 6 | 47 | 0 | 1 | `(x, y, z) => y * (EffectLeaves.Next() * x)` ; `(x, y, z) => EffectLeaves.Next() * (y * x)` ; `(x, y, z) => EffectLeaves.Next() * (x * y)` |
| {x, Next(), y} | signed | free | 12 | 6 | 48 | 0 | 0 | `y + ((0 - EffectLeaves.Next()) + x)` ; `(0 - EffectLeaves.Next()) + (y + x)` ; `(0 - EffectLeaves.Next()) + (x + y)` |
| {x, Next(), y} | signed | lambda | 12 | 6 | 47 | 0 | 1 | `(x, y, z) => y + ((0 - EffectLeaves.Next()) + x)` ; `(x, y, z) => (0 - EffectLeaves.Next()) + (y + x)` ; `(x, y, z) => (0 - EffectLeaves.Next()) + (x + y)` |
| {x, x, y} | sum | free | 12 | 1 | 0 | 0 | 0 | `y + (2 * x)` |
| {x, x, y} | sum | lambda | 12 | 1 | 0 | 0 | 0 | `(x, y, z) => y + (2 * x)` |
| {x, x, y} | product | free | 12 | 4 | 36 | 0 | 2 | `y * (x * x)` ; `y * (x ** 2)` ; `x * (y * x)` |
| {x, x, y} | product | lambda | 12 | 2 | 32 | 0 | 0 | `(x, y, z) => x * (x * y)` ; `(x, y, z) => y * (x ** 2)` |
| {x, x, y} | signed | free | 12 | 1 | 0 | 0 | 0 | `y` |
| {x, x, y} | signed | lambda | 12 | 1 | 0 | 0 | 0 | `(x, y, z) => y` |
