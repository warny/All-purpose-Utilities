# Reference campaign

Sign variant: requested (none), effective dual (DualSignConventionDisabled=False); SIGN-C requested (none), effective NegatedProductVariant=absent WithoutDual=absent DualSignConventionDisabled=False; SIGN-P1 requested (none), effective OppositeCoefficientVariant=absent OppositeProductWidened=absent.

K/N/F variant: requested (none), effective KNF3 (FactoredCoefficientFinishingDisabled=False, NegatedSumOrientationDisabled=False, FactorOrientationDisabled=False, OppositeFactorRecognitionDisabled=False).

Comparison: the checkout (branch, NegatedProductAbsorptionDisabled = false) against its reference (NegatedProductAbsorptionDisabled = true); dual convention of the checkout: on; other selectors: S5_KNF_VARIANT=(none), S5_REFERENCE_SWITCH=NegatedProductAbsorptionDisabled. H: the reference; F: H simplified again with the reference; branch: the active configuration.

| Corpus and class | Cases |
|---|---:|
| converge · both-throw | 2 |
| converge · not-F · NOT-FIXED | 2 |
| converge · not-F · fixed | 378 |
| converge · unchanged | 70478 |
| dag · unchanged | 151 |
| diff · not-F · NOT-FIXED | 1 |
| diff · not-F · fixed | 38 |
| diff · unchanged | 3961 |
| effects · F · fixed | 2 |
| effects · not-F · NOT-FIXED | 1 |
| effects · not-F · fixed | 23 |
| effects · unchanged | 3974 |
| terminate · not-F · NOT-FIXED | 3 |
| terminate · not-F · fixed | 330 |
| terminate · unchanged | 65937 |
