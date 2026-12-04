# MuscleForge

A new Android workout-tracking app based on the mockups in Google Drive at `/projects/muscle-forge/mockups`. This branch is a clean starting point for the new app and does not include the former application or backend integration.

The current implementation is an early prototype: it supports starting an empty workout or a saved workout, selecting several exercises while training, logging sets, a rest timer, and basic local history and progress. Exercises added to an active session do not change the saved workout. Data is stored on the device and may be lost if app data is cleared or the app is uninstalled. The visual design and features in the mockups are not yet complete; social functionality is not connected to a service.

## Build

Install .NET SDK 10.0.403, the matching `maui-android` workload, JDK 21, and Android SDK API 36/build tools 36.0.0. Then run:

```bash
dotnet restore src/MuscleForge.Mobile/MuscleForge.Mobile.csproj
dotnet build src/MuscleForge.Mobile/MuscleForge.Mobile.csproj -c Debug
```

The signed debug APK is produced under `src/MuscleForge.Mobile/bin/Debug/net10.0-android36.0/`. Linux ARM64 hosts may require native Android build-tool replacements; use an appropriately configured Android toolchain.

Manrope fonts are bundled under the [SIL Open Font License](src/MuscleForge.Mobile/Resources/Fonts/Manrope-OFL.txt).

## Exercise catalog

The app bundles [Free Exercise DB](https://github.com/yuhonas/free-exercise-db) at revision `f00c92c7dcf1216a928a52c3706c7ce8e2f71ed5`. The upstream `exercises.json` and its Unlicense are packaged with the app. On first launch the app imports the catalog, including the original exercise IDs and fields, into a local SQLite database in one transaction; later launches read the catalog from SQLite. If import fails, the exercise screen offers a retry. Catalog browsing and search work offline after import. Exercise images are requested from the same pinned GitHub revision and require an internet connection; the app shows a placeholder when an image is unavailable.

Existing prototype workout history, favorites, and routines are not migrated to source exercise IDs by this change. They remain stored in the prototype's existing local data format. As the source uses different names, older prototype names may not appear in the new catalog.
