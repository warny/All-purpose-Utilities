
## G1 â€” selection criteria
### `a * x + a * y + b * x`
    source:  ((a * x) + (a * y)) + (b * x)
    pass 1: (b * x) + (a * (x + y))
    pass 2: (b * x) + (a * (x + y))
    rules(pass1): FlattenMultiplicativeChainx3, FlattenAdditiveChainx1
### `x * y + x * z + y * z`
    source:  ((x * y) + (x * z)) + (y * z)
    pass 1: (y * z) + (x * (y + z))
    pass 2: (y * z) + (x * (y + z))
    rules(pass1): FlattenMultiplicativeChainx3, FlattenAdditiveChainx1
### `2 * a + 2 * b + a * c`
    source:  ((2 * a) + (2 * b)) + (a * c)
    pass 1: (2 * b) + (a * (2 + c))
    pass 2: (2 * b) + (a * (2 + c))
    rules(pass1): FlattenMultiplicativeChainx3, FlattenAdditiveChainx1
### `a * b * c + a * b * d + a * e`
    source:  (((a * b) * c) + ((a * b) * d)) + (a * e)
    pass 1: a * (e + (b * (c + d)))
    pass 2: a * (e + (b * (c + d)))
    rules(pass1): FlattenMultiplicativeChainx3, FlattenAdditiveChainx1
### `x ^ 2 * y + x ^ 2 * z + x * w`
    source:  (((x ** 2) * y) + ((x ** 2) * z)) + (x * w)
    pass 1: x * (w + (x * (y + z)))
    pass 2: x * (w + (x * (y + z)))
    rules(pass1): FlattenMultiplicativeChainx3, FlattenAdditiveChainx1
### `6 * x + 6 * y + 4 * z`
    source:  ((6 * x) + (6 * y)) + (4 * z)
    pass 1: (4 * z) + (6 * (x + y))
    pass 2: (4 * z) + (6 * (x + y))
    rules(pass1): FlattenMultiplicativeChainx3, FlattenAdditiveChainx1
### `a * c + b * c + a * d`
    source:  ((a * c) + (b * c)) + (a * d)
    pass 1: (b * c) + (a * (c + d))
    pass 2: (b * c) + (a * (c + d))
    rules(pass1): FlattenMultiplicativeChainx3, FlattenAdditiveChainx1
### `3 * a * c + 3 * b * c + 3 * a * d`
    source:  (((3 * a) * c) + ((3 * b) * c)) + ((3 * a) * d)
    pass 1: 3 * ((b * c) + (a * (c + d)))
    pass 2: 3 * ((b * c) + (a * (c + d)))
    rules(pass1): FlattenMultiplicativeChainx3, FlattenAdditiveChainx1

## G3 â€” association and permutation independence (F2)
### `9 * a * b ^ 2 + 3 * a * c + 6 * a ^ 2 * b`
    source:  (((9 * a) * (b ** 2)) + ((3 * a) * c)) + ((6 * (a ** 2)) * b)
    pass 1: a * ((3 * c) + (b * ((6 * a) + (9 * b))))
    pass 2: a * ((3 * c) + (b * ((6 * a) + (9 * b))))
    rules(pass1): FlattenMultiplicativeChainx3, FlattenAdditiveChainx1
### `3 * a * c + (6 * a ^ 2 * b + 9 * a * b ^ 2)`
    source:  ((3 * a) * c) + (((6 * (a ** 2)) * b) + ((9 * a) * (b ** 2)))
    pass 1: a * ((3 * c) + (b * ((6 * a) + (9 * b))))
    pass 2: a * ((3 * c) + (b * ((6 * a) + (9 * b))))
    rules(pass1): FlattenMultiplicativeChainx3, FlattenAdditiveChainx1
### `6 * b * a ^ 2 + 3 * c * a + 9 * b ^ 2 * a`
    source:  (((6 * b) * (a ** 2)) + ((3 * c) * a)) + ((9 * (b ** 2)) * a)
    pass 1: a * ((3 * c) + (b * ((6 * a) + (9 * b))))
    pass 2: a * ((3 * c) + (b * ((6 * a) + (9 * b))))
    rules(pass1): FlattenMultiplicativeChainx3, FlattenAdditiveChainx1
### `d * c + a * b + d * b + a * c`
    source:  (((d * c) + (a * b)) + (d * b)) + (a * c)
    pass 1: (c + b) * (d + a)
    pass 2: (c + b) * (d + a)
    rules(pass1): FlattenMultiplicativeChainx4, FlattenAdditiveChainx1

## G6 â€” reintegration
### `a * x + a * y + x + y`
    source:  (((a * x) + (a * y)) + x) + y
    pass 1: x + (y + (a * (x + y)))
    pass 2: x + (y + (a * (x + y)))
    rules(pass1): FlattenMultiplicativeChainx2, FlattenAdditiveChainx1
### `x * y + x + y + 1`
    source:  (((x * y) + x) + y) + 1
    pass 1: 1 + (y + (x * (1 + y)))
    pass 2: 1 + (y + (x * (1 + y)))
    rules(pass1): FlattenAdditiveChainx1, FlattenMultiplicativeChainx1
### `a * b + a + b + 1`
    source:  (((a * b) + a) + b) + 1
    pass 1: 1 + (b + (a * (1 + b)))
    pass 2: 1 + (b + (a * (1 + b)))
    rules(pass1): FlattenAdditiveChainx1, FlattenMultiplicativeChainx1
### `a * x + b * x + a * y + b * y + a + b`
    source:  (((((a * x) + (b * x)) + (a * y)) + (b * y)) + a) + b
    pass 1: (1 + (x + y)) * (a + b)
    pass 2: (1 + (x + y)) * (a + b)
    rules(pass1): FlattenMultiplicativeChainx4, FlattenAdditiveChainx1

