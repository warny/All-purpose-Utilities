# Reference campaign

Sign variant: requested (none), effective dual (DualSignConventionDisabled=False); SIGN-C requested (none), effective NegatedProductVariant=absent WithoutDual=absent DualSignConventionDisabled=False; SIGN-P1 requested (none), effective OppositeCoefficientVariant=absent OppositeProductWidened=absent.

K/N/F variant: requested (none), effective KNF3 (FactoredCoefficientFinishingDisabled=False, NegatedSumOrientationDisabled=False, FactorOrientationDisabled=False, OppositeFactorRecognitionDisabled=False).

Comparison: the checkout (branch, OppositeCoefficientFactoringDisabled = false) against its reference (OppositeCoefficientFactoringDisabled = true); dual convention of the checkout: on; other selectors: S5_KNF_VARIANT=(none), S5_REFERENCE_SWITCH=(none). H: the reference; F: H simplified again with the reference; branch: the active configuration.

| Corpus and class | Cases |
|---|---:|
| converge · both-throw | 2 |
| converge · not-F · NOT-FIXED | 1 |
| converge · not-F · fixed | 30 |
| converge · unchanged | 70827 |
| dag · unchanged | 151 |
| diff · not-F · fixed | 1 |
| diff · unchanged | 3999 |
| effects · unchanged | 4000 |
| terminate · unchanged | 66270 |
