# Versioning, support, and maintenance

This page applies to the packages of the synchronized `omy.Utils` product train. The parser packages also follow the
[production support contract](../parser/ProductionSupportContract.md). `omy.Utils.Collections` is
[provisional](ProvisionalVersioning.md): any of its versions may break compatibility.

## Versioning

Versions are written `MAJOR.MINOR.PATCH`:

- **patch** (`2.0.1`): fixes only, no intentional incompatible change of the public API;
- **minor** (`2.1.0`): additions, and possibly incompatible changes. Each one is listed in `CHANGELOG.md` with its
  migration, and accepted in the matching file of `eng/api-breaking-changes`;
- **major** (`3.0.0`): a broad redesign.

This is less strict than [Semantic Versioning](https://semver.org), which reserves incompatible changes for major versions.
Pin an exact version, and read the changelog before moving to a new minor version.

All the packages of the train share one version. Upgrade them together.

## Support

- Only the latest published stable version receives fixes. A fix is not ported to earlier versions.
- Release candidates are no longer supported once the stable version is published.
- The project is maintained on a best-effort basis, without a guaranteed response time.
- Report a bug with the [bug report form](https://github.com/warny/All-purpose-Utilities/issues/new?template=bug_report.yml).

## Publishing an urgent fix

1. Create a branch from the tag of the published version, for example `git switch -c fix/2.0.1 v2.0.0`. Starting from
   `master` would also publish the changes made since.
2. Add a test that reproduces the bug, then fix it.
3. Set `2.0.1` in `ProductTrainVersion` (`Directory.Build.props`), `eng/product-train-manifest.json` (`version` and
   `name`), the consumers of `tests/PackagedAcceptance`, and the two versions of the
   [Visual Studio extension](VisualStudioExtension.md#bumping-the-version).
4. In the manifest, set `publishedVersion` to the latest stable version, and `apiBreakAcceptanceFile` to a new file
   without any accepted difference.
5. Add the version to `CHANGELOG.md`.
6. Update the version written in the documentation, push the branch, run `Full release quality gates` manually on it, and
   wait until it is green.
7. Publish this run as described in [Releasing and publishing](../releasing.md), then create the tag and the GitHub release.
8. Apply the fix and its test to `master` too.

The whole train is published again, even when one package changes. Do not skip a gate to go faster.

## Withdrawing a version

A version published on NuGet.org cannot be deleted or replaced. It can be hidden from search and from new installations;
projects that already use it can still restore it.

1. **Unlist** every package of the train for this version: on NuGet.org, *Manage package* → *Listing*, or
   `dotnet nuget delete <package> <version> --source https://api.nuget.org/v3/index.json --api-key <key>`, which only
   unlists on NuGet.org.
2. **Deprecate** the version on NuGet.org, with the reason and the version to use instead: existing users then see a warning
   in their tools.
3. For a vulnerability, also publish a GitHub security advisory.
4. Mark the GitHub release as withdrawn, and explain why in `CHANGELOG.md`.
5. Publish a fixed version, under a new number, as described above. The withdrawn number is never used again.
