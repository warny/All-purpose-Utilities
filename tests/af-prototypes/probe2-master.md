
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

