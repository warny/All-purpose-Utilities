
## E â€” coefficient factoring (brief Â§8)
### `2 * x + 2 * (1 + x)`
    source:  (2 * x) + (2 * (1 + x))
    pass 1: 2 * (1 + (2 * x))
    pass 2: 2 * (1 + (2 * x))
    rules(pass1): FlattenAdditiveChainx2, FlattenMultiplicativeChainx2, AdditionOfEqualsElementsx1
### `2 * sin(x) + 2 * (1 + sin(x))`
    source:  (2 * Double.Sin(x)) + (2 * (1 + Double.Sin(x)))
    pass 1: 2 * (Double.Sin(x) + (1 + Double.Sin(x)))
    pass 2: 2 * (1 + (2 * Double.Sin(x)))
    pass 3: 2 * (1 + (2 * Double.Sin(x)))
    rules(pass1): SinConversionMathx4, FlattenAdditiveChainx2, FlattenMultiplicativeChainx2, AdditionOfEqualsElementsx1
### `2 * cos(x) + 2 * (1 + cos(x))`
    source:  (2 * Double.Cos(x)) + (2 * (1 + Double.Cos(x)))
    pass 1: 2 * (Double.Cos(x) + (1 + Double.Cos(x)))
    pass 2: 2 * (1 + (2 * Double.Cos(x)))
    pass 3: 2 * (1 + (2 * Double.Cos(x)))
    rules(pass1): CosConversionMathx4, FlattenAdditiveChainx2, FlattenMultiplicativeChainx2, AdditionOfEqualsElementsx1
### `a * x + a * (1 + x)`
    source:  (a * x) + (a * (1 + x))
    pass 1: a * (1 + (2 * x))
    pass 2: a * (1 + (2 * x))
    rules(pass1): FlattenAdditiveChainx2, FlattenMultiplicativeChainx2, AdditionOfEqualsElementsx1
### `a * sin(x) + a * (1 + sin(x))`
    source:  (a * Double.Sin(x)) + (a * (1 + Double.Sin(x)))
    pass 1: a * (Double.Sin(x) + (1 + Double.Sin(x)))
    pass 2: a * (1 + (2 * Double.Sin(x)))
    pass 3: a * (1 + (2 * Double.Sin(x)))
    rules(pass1): SinConversionMathx4, FlattenAdditiveChainx2, FlattenMultiplicativeChainx2, AdditionOfEqualsElementsx1
### `2 * (x + y) + 2 * (x + z)`
    source:  (2 * (x + y)) + (2 * (x + z))
    pass 1: 2 * (y + (z + (2 * x)))
    pass 2: 2 * (y + (z + (2 * x)))
    rules(pass1): FlattenAdditiveChainx4, FlattenMultiplicativeChainx2, AdditionOfEqualsElementsx1
### `2 * sin(x) - 2 * (1 + sin(x))`
    source:  (2 * Double.Sin(x)) - (2 * (1 + Double.Sin(x)))
    pass 1: -2
    pass 2: -2
    rules(pass1): SinConversionMathx4, FlattenAdditiveChainx2, FlattenMultiplicativeChainx2, SubstractionOfEqualsElementsx1
### `2 * (1 + sin(x)) - 2 * sin(x)`
    source:  (2 * (1 + Double.Sin(x))) - (2 * Double.Sin(x))
    pass 1: 2
    pass 2: 2
    rules(pass1): SinConversionMathx4, FlattenAdditiveChainx2, FlattenMultiplicativeChainx2, SubstractionOfEqualsElementsx1
### `2 * (1 + sin(x)) + 2 * sin(x)`
    source:  (2 * (1 + Double.Sin(x))) + (2 * Double.Sin(x))
    pass 1: 2 * ((1 + Double.Sin(x)) + Double.Sin(x))
    pass 2: 2 * (1 + (2 * Double.Sin(x)))
    pass 3: 2 * (1 + (2 * Double.Sin(x)))
    rules(pass1): SinConversionMathx4, FlattenAdditiveChainx2, FlattenMultiplicativeChainx2, AdditionOfEqualsElementsx1
### `(2 * (1 + sin(x))) + (sin(x) * 2)`
    source:  (2 * (1 + Double.Sin(x))) + (Double.Sin(x) * 2)
    pass 1: 2 * ((1 + Double.Sin(x)) + Double.Sin(x))
    pass 2: 2 * (1 + (2 * Double.Sin(x)))
    pass 3: 2 * (1 + (2 * Double.Sin(x)))
    rules(pass1): SinConversionMathx4, FlattenAdditiveChainx2, FlattenMultiplicativeChainx2, AdditionOfEqualsElementsx1
### `2 * (sin(x) + 1) + 2 * sin(x)`
    source:  (2 * (Double.Sin(x) + 1)) + (2 * Double.Sin(x))
    pass 1: 2 * ((1 + Double.Sin(x)) + Double.Sin(x))
    pass 2: 2 * (1 + (2 * Double.Sin(x)))
    pass 3: 2 * (1 + (2 * Double.Sin(x)))
    rules(pass1): SinConversionMathx4, FlattenAdditiveChainx2, FlattenMultiplicativeChainx2, AdditionOfEqualsElementsx1
### `sin(x) * 2 + (1 + sin(x)) * 2`
    source:  (Double.Sin(x) * 2) + ((1 + Double.Sin(x)) * 2)
    pass 1: 2 * (Double.Sin(x) + (1 + Double.Sin(x)))
    pass 2: 2 * (1 + (2 * Double.Sin(x)))
    pass 3: 2 * (1 + (2 * Double.Sin(x)))
    rules(pass1): SinConversionMathx4, FlattenAdditiveChainx2, FlattenMultiplicativeChainx2, AdditionOfEqualsElementsx1
### `2 * sin(x) + (2 + 2 * sin(x))`
    source:  (2 * Double.Sin(x)) + (2 + (2 * Double.Sin(x)))
    pass 1: 2 + (4 * Double.Sin(x))
    pass 2: 2 + (4 * Double.Sin(x))
    rules(pass1): FlattenMultiplicativeChainx2, SinConversionMathx2, FlattenAdditiveChainx1
### `2 * x + (2 + 2 * x)`
    source:  (2 * x) + (2 + (2 * x))
    pass 1: 2 + (4 * x)
    pass 2: 2 + (4 * x)
    rules(pass1): FlattenMultiplicativeChainx2, FlattenAdditiveChainx1
### `3 * sin(x) + 3 * (y + sin(x))`
    source:  (3 * Double.Sin(x)) + (3 * (y + Double.Sin(x)))
    pass 1: 3 * (Double.Sin(x) + (y + Double.Sin(x)))
    pass 2: 3 * (y + (2 * Double.Sin(x)))
    pass 3: 3 * (y + (2 * Double.Sin(x)))
    rules(pass1): SinConversionMathx4, FlattenAdditiveChainx2, FlattenMultiplicativeChainx2, AdditionOfEqualsElementsx1
### `2 * sin(x) + (2 * (1 + sin(x)) + 5)`
    source:  (2 * Double.Sin(x)) + ((2 * (1 + Double.Sin(x))) + 5)
    pass 1: 5 + (2 * ((1 + Double.Sin(x)) + Double.Sin(x)))
    pass 2: 5 + (2 * (1 + (2 * Double.Sin(x))))
    pass 3: 5 + (2 * (1 + (2 * Double.Sin(x))))
    rules(pass1): SinConversionMathx10, FlattenAdditiveChainx6, FlattenMultiplicativeChainx5, AdditionOfEqualsElementsx1

## F2 â€” reference table
### `6 * a ^ 2 * b + 9 * a * b ^ 2 + 3 * a * c`
    source:  (((6 * (a ** 2)) * b) + ((9 * a) * (b ** 2))) + ((3 * a) * c)
    pass 1: a * ((3 * c) + (b * ((6 * a) + (9 * b))))
    pass 2: a * ((3 * c) + (b * ((6 * a) + (9 * b))))
    rules(pass1): FlattenMultiplicativeChainx3, FlattenAdditiveChainx1

## F3 â€” numeric coefficients
### `6 * x + 9 * y`
    source:  (6 * x) + (9 * y)
    pass 1: (6 * x) + (9 * y)
    pass 2: (6 * x) + (9 * y)
    rules(pass1): FlattenMultiplicativeChainx2, FlattenAdditiveChainx1
### `12 * x + 18 * y + 30 * z`
    source:  ((12 * x) + (18 * y)) + (30 * z)
    pass 1: (12 * x) + ((18 * y) + (30 * z))
    pass 2: (12 * x) + ((18 * y) + (30 * z))
    rules(pass1): FlattenMultiplicativeChainx3, FlattenAdditiveChainx1
### `0.5 * x + 1.5 * y`
    source:  (0.5 * x) + (1.5 * y)
    pass 1: (0.5 * x) + (1.5 * y)
    pass 2: (0.5 * x) + (1.5 * y)
    rules(pass1): FlattenMultiplicativeChainx2, FlattenAdditiveChainx1
### `-6 * x + 9 * y`
    source:  (-6 * x) + (9 * y)
    pass 1: (-6 * x) + (9 * y)
    pass 2: (-6 * x) + (9 * y)
    rules(pass1): FlattenMultiplicativeChainx2, FlattenAdditiveChainx1
### `2 * x - 2 * y`
    source:  (2 * x) - (2 * y)
    pass 1: 2 * ((0 - y) + x)
    pass 2: 2 * ((0 - y) + x)
    rules(pass1): FlattenMultiplicativeChainx2, FlattenAdditiveChainx1
### `6 * x + 9`
    source:  (6 * x) + 9
    pass 1: 9 + (6 * x)
    pass 2: 9 + (6 * x)
    rules(pass1): FlattenAdditiveChainx1, FlattenMultiplicativeChainx1
### `4 * x + 6 * y + 8 * z`
    source:  ((4 * x) + (6 * y)) + (8 * z)
    pass 1: (4 * x) + ((6 * y) + (8 * z))
    pass 2: (4 * x) + ((6 * y) + (8 * z))
    rules(pass1): FlattenMultiplicativeChainx3, FlattenAdditiveChainx1

## F4 â€” symbolic factors
### `a * b + a * c`
    source:  (a * b) + (a * c)
    pass 1: a * (b + c)
    pass 2: a * (b + c)
    rules(pass1): FlattenMultiplicativeChainx2, FlattenAdditiveChainx1
### `a ^ 2 * b + a * b ^ 2`
    source:  ((a ** 2) * b) + (a * (b ** 2))
    pass 1: b * (a * (a + b))
    pass 2: b * (a * (a + b))
    rules(pass1): FlattenMultiplicativeChainx2, FlattenAdditiveChainx1
### `sin(x) * a + sin(x) * b`
    source:  (Double.Sin(x) * a) + (Double.Sin(x) * b)
    pass 1: (a + b) * Double.Sin(x)
    pass 2: (a + b) * Double.Sin(x)
    rules(pass1): FlattenMultiplicativeChainx2, SinConversionMathx2, FlattenAdditiveChainx1
### `(a + b) * c + (a + b) * d`
    source:  ((a + b) * c) + ((a + b) * d)
    pass 1: (c + d) * (a + b)
    pass 2: (c + d) * (a + b)
    rules(pass1): FlattenAdditiveChainx6, FlattenMultiplicativeChainx2, AdditionOfEqualsElementsx1
### `(a / b) * c + (a / b) * d`
    source:  ((a / b) * c) + ((a / b) * d)
    pass 1: (a * (c + d)) / b
    pass 2: (a * (c + d)) / b
    rules(pass1): FlattenMultiplicativeChainx4
### `(a / b) ^ 2 + (a / b)`
    source:  ((a / b) ** 2) + (a / b)
    pass 1: (a / b) + ((a ** 2) / (b ** 2))
    pass 2: (a / b) + ((a ** 2) / (b ** 2))
    rules(pass1): FlattenMultiplicativeChainx4, PowerOfMultiplicativeChainx1
### `a * b * x + a * b * y + a * b * z`
    source:  (((a * b) * x) + ((a * b) * y)) + ((a * b) * z)
    pass 1: a * (b * (x + (y + z)))
    pass 2: a * (b * (x + (y + z)))
    rules(pass1): FlattenMultiplicativeChainx3, FlattenAdditiveChainx1

## G2 â€” overlapping groups
### `a * b + a * c + d * b + d * c`
    source:  (((a * b) + (a * c)) + (d * b)) + (d * c)
    pass 1: (b + c) * (a + d)
    pass 2: (b + c) * (a + d)
    rules(pass1): FlattenMultiplicativeChainx4, FlattenAdditiveChainx1
### `a * c + b * c + a * d + b * d`
    source:  (((a * c) + (b * c)) + (a * d)) + (b * d)
    pass 1: (c + d) * (a + b)
    pass 2: (c + d) * (a + b)
    rules(pass1): FlattenMultiplicativeChainx4, FlattenAdditiveChainx1
### `x * y + x + y + 1`
    source:  (((x * y) + x) + y) + 1
    pass 1: 1 + (y + (x * (1 + y)))
    pass 2: 1 + (y + (x * (1 + y)))
    rules(pass1): FlattenAdditiveChainx1, FlattenMultiplicativeChainx1

## H â€” composite factors
### `x + y + a * (x + y)`
    source:  (x + y) + (a * (x + y))
    pass 1: (1 + a) * (x + y)
    pass 2: (1 + a) * (x + y)
    rules(pass1): FlattenAdditiveChainx4, FlattenMultiplicativeChainx1, AdditionOfEqualsElementsx1
### `(x + y) + (x + y) * a`
    source:  (x + y) + ((x + y) * a)
    pass 1: (1 + a) * (x + y)
    pass 2: (1 + a) * (x + y)
    rules(pass1): FlattenAdditiveChainx4, FlattenMultiplicativeChainx1, AdditionOfEqualsElementsx1
### `(a * b) ^ x * sin(z) * (a * b)`
    source:  (((a * b) ** x) * Double.Sin(z)) * (a * b)
    pass 1: a * (b * (((a * b) ** x) * Double.Sin(z)))
    pass 2: a * (b * (((a * b) ** x) * Double.Sin(z)))
    rules(pass1): FlattenMultiplicativeChainx5, SinConversionMathx4
### `(a * b) * (a * b) ^ x`
    source:  (a * b) * ((a * b) ** x)
    pass 1: (a * b) ** (1 + x)
    pass 2: (a * b) ** (1 + x)
    rules(pass1): FlattenMultiplicativeChainx5, FlattenAdditiveChainx2
### `(x + y) * a - (x + y)`
    source:  ((x + y) * a) - (x + y)
    pass 1: (0 - x) + ((0 - y) + (a * (x + y)))
    pass 2: (0 - x) + ((0 - y) + (a * (x + y)))
    rules(pass1): FlattenAdditiveChainx7, FlattenMultiplicativeChainx3, SubstractionWithAdditionx1

## K3/K4 â€” common factors and remarkable identities
### `6 * x ^ 3 - 18 * x ^ 2 + 12 * x`
    source:  ((6 * (x ** 3)) - (18 * (x ** 2))) + (12 * x)
    pass 1: x * (12 + (x * (-18 + (6 * x))))
    pass 2: x * (12 + (x * (-18 + (6 * x))))
    rules(pass1): FlattenMultiplicativeChainx3, FlattenAdditiveChainx1
### `x ^ 2 - y ^ 2`
    source:  (x ** 2) - (y ** 2)
    pass 1: (0 - (y ** 2)) + (x ** 2)
    pass 2: (0 - (y ** 2)) + (x ** 2)
    rules(pass1): FlattenAdditiveChainx1
### `x ^ 2 + 2 * x * y + y ^ 2`
    source:  ((x ** 2) + ((2 * x) * y)) + (y ** 2)
    pass 1: (x * (x + (2 * y))) + (y ** 2)
    pass 2: (x * (x + (2 * y))) + (y ** 2)
    rules(pass1): FlattenMultiplicativeChainx1, FlattenAdditiveChainx1
### `x ^ 2 - 2 * x * y + y ^ 2`
    source:  ((x ** 2) - ((2 * x) * y)) + (y ** 2)
    pass 1: (x * (x + (-2 * y))) + (y ** 2)
    pass 2: (x * (x + (-2 * y))) + (y ** 2)
    rules(pass1): FlattenMultiplicativeChainx1, FlattenAdditiveChainx1
### `x ^ 3 - y ^ 3`
    source:  (x ** 3) - (y ** 3)
    pass 1: (0 - (y ** 3)) + (x ** 3)
    pass 2: (0 - (y ** 3)) + (x ** 3)
    rules(pass1): FlattenAdditiveChainx1
### `x ^ 3 + y ^ 3`
    source:  (x ** 3) + (y ** 3)
    pass 1: (x ** 3) + (y ** 3)
    pass 2: (x ** 3) + (y ** 3)
    rules(pass1): FlattenAdditiveChainx1
### `x ^ 3 + 3 * x ^ 2 * y + 3 * x * y ^ 2 + y ^ 3`
    source:  (((x ** 3) + ((3 * (x ** 2)) * y)) + ((3 * x) * (y ** 2))) + (y ** 3)
    pass 1: (x * ((3 * (y ** 2)) + (x * (x + (3 * y))))) + (y ** 3)
    pass 2: (x * ((3 * (y ** 2)) + (x * (x + (3 * y))))) + (y ** 3)
    rules(pass1): FlattenMultiplicativeChainx2, FlattenAdditiveChainx1
### `(x - y) * (x + y)`
    source:  (x - y) * (x + y)
    pass 1: (x + y) * ((0 - y) + x)
    pass 2: (x + y) * ((0 - y) + x)
    rules(pass1): FlattenAdditiveChainx2, FlattenMultiplicativeChainx1
### `(x + y) ^ 2`
    source:  (x + y) ** 2
    pass 1: (x + y) ** 2
    pass 2: (x + y) ** 2
    rules(pass1): FlattenAdditiveChainx1
### `(x - 1) * (x - 2)`
    source:  (x - 1) * (x - 2)
    pass 1: (-2 + x) * (-1 + x)
    pass 2: (-2 + x) * (-1 + x)
    rules(pass1): FlattenAdditiveChainx2, FlattenMultiplicativeChainx1

## K5/K6 â€” second degree
### `2 * x ^ 2 - 6 * x + 4`
    source:  ((2 * (x ** 2)) - (6 * x)) + 4
    pass 1: 4 + (x * (-6 + (2 * x)))
    pass 2: 4 + (x * (-6 + (2 * x)))
    rules(pass1): FlattenMultiplicativeChainx2, FlattenAdditiveChainx1
### `x ^ 2 - 5 * x + 6`
    source:  ((x ** 2) - (5 * x)) + 6
    pass 1: 6 + (x * (-5 + x))
    pass 2: 6 + (x * (-5 + x))
    rules(pass1): FlattenMultiplicativeChainx1, FlattenAdditiveChainx1
### `x ^ 2 - 2 * x + 1`
    source:  ((x ** 2) - (2 * x)) + 1
    pass 1: 1 + (x * (-2 + x))
    pass 2: 1 + (x * (-2 + x))
    rules(pass1): FlattenMultiplicativeChainx1, FlattenAdditiveChainx1
### `4 * x ^ 2 - 1`
    source:  (4 * (x ** 2)) - 1
    pass 1: -1 + (4 * (x ** 2))
    pass 2: -1 + (4 * (x ** 2))
    rules(pass1): FlattenAdditiveChainx1, FlattenMultiplicativeChainx1
### `x ^ 2 - 2`
    source:  (x ** 2) - 2
    pass 1: -2 + (x ** 2)
    pass 2: -2 + (x ** 2)
    rules(pass1): FlattenAdditiveChainx1
### `x ^ 2 + 1`
    source:  (x ** 2) + 1
    pass 1: 1 + (x ** 2)
    pass 2: 1 + (x ** 2)
    rules(pass1): FlattenAdditiveChainx1
### `a * x ^ 2 + b * x + c`
    source:  ((a * (x ** 2)) + (b * x)) + c
    pass 1: c + (x * (b + (a * x)))
    pass 2: c + (x * (b + (a * x)))
    rules(pass1): FlattenMultiplicativeChainx2, FlattenAdditiveChainx1

## K7 â€” third degree
### `x ^ 3 - 6 * x ^ 2 + 11 * x - 6`
    source:  (((x ** 3) - (6 * (x ** 2))) + (11 * x)) - 6
    pass 1: -6 + (x * (11 + (x * (-6 + x))))
    pass 2: -6 + (x * (11 + (x * (-6 + x))))
    rules(pass1): FlattenMultiplicativeChainx2, FlattenAdditiveChainx1
### `x ^ 3 - 1`
    source:  (x ** 3) - 1
    pass 1: -1 + (x ** 3)
    pass 2: -1 + (x ** 3)
    rules(pass1): FlattenAdditiveChainx1
### `x ^ 3 + 8`
    source:  (x ** 3) + 8
    pass 1: 8 + (x ** 3)
    pass 2: 8 + (x ** 3)
    rules(pass1): FlattenAdditiveChainx1
### `x ^ 3 - 3 * x + 2`
    source:  ((x ** 3) - (3 * x)) + 2
    pass 1: 2 + (x * (-3 + (x ** 2)))
    pass 2: 2 + (x * (-3 + (x ** 2)))
    rules(pass1): FlattenAdditiveChainx1, FlattenMultiplicativeChainx1

## K8/K9 â€” substitution
### `x ^ 4 - 5 * x ^ 2 + 4`
    source:  ((x ** 4) - (5 * (x ** 2))) + 4
    pass 1: 4 + ((-5 + (x ** 2)) * (x ** 2))
    pass 2: 4 + ((-5 + (x ** 2)) * (x ** 2))
    rules(pass1): FlattenAdditiveChainx1, FlattenMultiplicativeChainx1
### `x ^ 6 - 9 * x ^ 3 + 8`
    source:  ((x ** 6) - (9 * (x ** 3))) + 8
    pass 1: 8 + ((-9 + (x ** 3)) * (x ** 3))
    pass 2: 8 + ((-9 + (x ** 3)) * (x ** 3))
    rules(pass1): FlattenAdditiveChainx1, FlattenMultiplicativeChainx1
### `x ^ 6 - 6 * x ^ 4 + 11 * x ^ 2 - 6`
    source:  (((x ** 6) - (6 * (x ** 4))) + (11 * (x ** 2))) - 6
    pass 1: -6 + ((11 + ((-6 + (x ** 2)) * (x ** 2))) * (x ** 2))
    pass 2: -6 + ((11 + ((-6 + (x ** 2)) * (x ** 2))) * (x ** 2))
    rules(pass1): FlattenMultiplicativeChainx2, FlattenAdditiveChainx1
### `sin(x) ^ 2 - 3 * sin(x) + 2`
    source:  ((Double.Sin(x) ** 2) - (3 * Double.Sin(x))) + 2
    pass 1: 2 + ((-3 * Double.Sin(x)) + (Double.Sin(x) ** 2))
    pass 2: 2 + ((-3 * Double.Sin(x)) + (Double.Sin(x) ** 2))
    rules(pass1): SinConversionMathx8, FlattenMultiplicativeChainx2
### `(a + b) ^ 2 - 3 * (a + b) + 2`
    source:  (((a + b) ** 2) - (3 * (a + b))) + 2
    pass 1: 2 + ((-3 * (a + b)) + ((a + b) ** 2))
    pass 2: 2 + ((-3 * (a + b)) + ((a + b) ** 2))
    rules(pass1): FlattenAdditiveChainx7, FlattenMultiplicativeChainx2
### `a * x ^ 4 + b * x ^ 2 + c`
    source:  ((a * (x ** 4)) + (b * (x ** 2))) + c
    pass 1: c + ((b + (a * (x ** 2))) * (x ** 2))
    pass 2: c + ((b + (a * (x ** 2))) * (x ** 2))
    rules(pass1): FlattenMultiplicativeChainx2, FlattenAdditiveChainx1

## K10 â€” symbolic coefficients
### `a * x ^ 2 + (a + b) * x + b`
    source:  ((a * (x ** 2)) + ((a + b) * x)) + b
    pass 1: b + ((x * (a + b)) + (a * (x ** 2)))
    pass 2: b + ((x * (a + b)) + (a * (x ** 2)))
    rules(pass1): FlattenAdditiveChainx4, FlattenMultiplicativeChainx4
### `a ^ 2 * x ^ 2 - b ^ 2`
    source:  ((a ** 2) * (x ** 2)) - (b ** 2)
    pass 1: ((a ** 2) * (x ** 2)) + (0 - (b ** 2))
    pass 2: ((a ** 2) * (x ** 2)) + (0 - (b ** 2))
    rules(pass1): FlattenAdditiveChainx1, FlattenMultiplicativeChainx1

## J5 â€” sign forms
### `-(2 * x) + (-2) * x`
    source:  (-(2 * x)) + (-2 * x)
    pass 1: -4 * x
    pass 2: -4 * x
    rules(pass1): FlattenMultiplicativeChainx2, FlattenAdditiveChainx1
### `2 * (0 - x) + (-(2 * x))`
    source:  (2 * (0 - x)) + (-(2 * x))
    pass 1: -(4 * x)
    pass 2: -(4 * x)
    rules(pass1): FlattenMultiplicativeChainx6, FlattenAdditiveChainx2
### `(-2) * x - 2 * (0 - x)`
    source:  (-2 * x) - (2 * (0 - x))
    pass 1: 0
    pass 2: 0
    rules(pass1): FlattenMultiplicativeChainx4, FlattenAdditiveChainx2
### `0 - 2 * x - 2 * (0 - y)`
    source:  (0 - (2 * x)) - (2 * (0 - y))
    pass 1: 2 * ((0 - x) + y)
    pass 2: 2 * ((0 - x) + y)
    rules(pass1): FlattenMultiplicativeChainx4, FlattenAdditiveChainx3
### `(0 - x) + ((0 - y) + (z / w))`
    source:  (0 - x) + ((0 - y) + (z / w))
    pass 1: (0 - x) + ((0 - y) + (z / w))
    pass 2: (0 - x) + ((0 - y) + (z / w))
    rules(pass1): FlattenMultiplicativeChainx5, FlattenAdditiveChainx3
### `0 - (-2 * z)`
    source:  0 - (-2 * z)
    pass 1: 2 * z
    pass 2: 2 * z
    rules(pass1): FlattenMultiplicativeChainx1, FlattenAdditiveChainx1

## H1 â€” flattened composite factor
### `x + (y + a * (x + y))`
    source:  x + (y + (a * (x + y)))
    pass 1: x + (y + (a * (x + y)))
    pass 2: x + (y + (a * (x + y)))
    rules(pass1): FlattenAdditiveChainx4, FlattenMultiplicativeChainx2
### `y + a * (x + y) + x`
    source:  (y + (a * (x + y))) + x
    pass 1: y + (x + (a * (x + y)))
    pass 2: y + (x + (a * (x + y)))
    rules(pass1): FlattenAdditiveChainx4, FlattenMultiplicativeChainx2
### `a * (x + y) + x + y`
    source:  ((a * (x + y)) + x) + y
    pass 1: x + (y + (a * (x + y)))
    pass 2: x + (y + (a * (x + y)))
    rules(pass1): FlattenAdditiveChainx4, FlattenMultiplicativeChainx2
### `x + y - a * (x + y)`
    source:  (x + y) - (a * (x + y))
    pass 1: (1 + (0 - a)) * (x + y)
    pass 2: (1 + (0 - a)) * (x + y)
    rules(pass1): FlattenAdditiveChainx4, FlattenMultiplicativeChainx1, SubstractionOfEqualsElementsx1
### `x + y + (x + y) * (a + b)`
    source:  (x + y) + ((x + y) * (a + b))
    pass 1: (1 + (a + b)) * (x + y)
    pass 2: (1 + (a + b)) * (x + y)
    rules(pass1): FlattenAdditiveChainx6, FlattenMultiplicativeChainx1, AdditionOfEqualsElementsx1
### `2 * x + 2 * y + a * (x + y)`
    source:  ((2 * x) + (2 * y)) + (a * (x + y))
    pass 1: (2 + a) * (x + y)
    pass 2: (2 + a) * (x + y)
    rules(pass1): FlattenAdditiveChainx4, FlattenMultiplicativeChainx3, AdditionOfEqualsElementsx1
### `(x + y) * a - (x + y)`
    source:  ((x + y) * a) - (x + y)
    pass 1: (0 - x) + ((0 - y) + (a * (x + y)))
    pass 2: (0 - x) + ((0 - y) + (a * (x + y)))
    rules(pass1): FlattenAdditiveChainx7, FlattenMultiplicativeChainx3, SubstractionWithAdditionx1
### `(x + y) * a + (x + y)`
    source:  ((x + y) * a) + (x + y)
    pass 1: (1 + a) * (x + y)
    pass 2: (1 + a) * (x + y)
    rules(pass1): FlattenAdditiveChainx4, FlattenMultiplicativeChainx1, AdditionOfEqualsElementsx1
### `x * y + x + y + 1`
    source:  (((x * y) + x) + y) + 1
    pass 1: 1 + (y + (x * (1 + y)))
    pass 2: 1 + (y + (x * (1 + y)))
    rules(pass1): FlattenAdditiveChainx1, FlattenMultiplicativeChainx1

## K10 / admission of sum factors
### `a * x ^ 2 + (a + b) * x + b`
    source:  ((a * (x ** 2)) + ((a + b) * x)) + b
    pass 1: b + ((x * (a + b)) + (a * (x ** 2)))
    pass 2: b + ((x * (a + b)) + (a * (x ** 2)))
    rules(pass1): FlattenAdditiveChainx4, FlattenMultiplicativeChainx4
### `(a + b) * x + (a + b) * y + c`
    source:  (((a + b) * x) + ((a + b) * y)) + c
    pass 1: c + ((x + y) * (a + b))
    pass 2: c + ((x + y) * (a + b))
    rules(pass1): FlattenAdditiveChainx8, FlattenMultiplicativeChainx2, AdditionOfEqualsElementsx1
### `x * (1 + y) + x * (2 + y)`
    source:  (x * (1 + y)) + (x * (2 + y))
    pass 1: x * (3 + (2 * y))
    pass 2: x * (3 + (2 * y))
    rules(pass1): FlattenAdditiveChainx4, FlattenMultiplicativeChainx2, AdditionOfEqualsElementsx1

## E â€” sum factor with a call outside K
### `2 * sin(x) + 2 * (y + sin(x)) + 2 * z`
    source:  ((2 * Double.Sin(x)) + (2 * (y + Double.Sin(x)))) + (2 * z)
    pass 1: 2 * ((Double.Sin(x) + (y + Double.Sin(x))) + z)
    pass 2: 2 * (y + (z + (2 * Double.Sin(x))))
    pass 3: 2 * (y + (z + (2 * Double.Sin(x))))
    rules(pass1): SinConversionMathx6, FlattenMultiplicativeChainx3, FlattenAdditiveChainx3, AdditionOfEqualsElementsx2
### `sin(x) + (1 + sin(x)) * y`
    source:  Double.Sin(x) + ((1 + Double.Sin(x)) * y)
    pass 1: (y * (1 + Double.Sin(x))) + Double.Sin(x)
    pass 2: (y * (1 + Double.Sin(x))) + Double.Sin(x)
    rules(pass1): SinConversionMathx4, FlattenAdditiveChainx2, FlattenMultiplicativeChainx1

