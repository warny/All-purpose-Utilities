# Comparer and canonical-order invariants

| Invariant | Checks | Violations |
|---|---:|---:|
| Equals(a,b) == Equals(S(a),S(b)) | 28000 | 20 |
| alpha-equivalent lambdas | 28000 | 0 |
| hash consistent | 325188 | 0 |
| reflexive (rebuilt copy) | 28000 | 0 |
| scope case: block alpha | 1 | 0 |
| scope case: captured distinct free, same name | 1 | 0 |
| scope case: captured same free | 1 | 0 |
| scope case: commuted bound sum | 1 | 0 |
| scope case: int 1 vs double 1.0 constant (documented exact cross-type numeric model) | 1 | 0 |
| scope case: nested alpha | 1 | 0 |
| scope case: nested commuted binders (a + b) | 1 | 0 |
| scope case: nested swapped binders (a - b) | 1 | 0 |
| scope case: shadowing | 1 | 0 |
| symmetric | 560000 | 0 |
| transitive | 644988 | 0 |
