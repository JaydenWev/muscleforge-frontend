# AI agent instructions

## Project context

- This repository is the standalone MuscleForge Android workout-tracking app. It is a .NET MAUI app targeting Android (`net10.0-android36.0`), written in C# with XAML where appropriate.
- `README.md` is a useful reference for the current prototype, build requirements, local data behavior, and bundled exercise catalog, but reading it is not a prerequisite for making changes.
- Use the mockups in Google Drive at `/projects/muscle-forge/mockups` as the product-design reference when available. Do not invent access to mockups; if they are unavailable, follow existing app patterns and state the limitation when relevant.
- The app is designed to work without an account or cloud sync. Workout and history data are stored locally on the device.

## App structure and conventions

- App startup and font registration live in `src/MuscleForge.Mobile/MauiProgram.cs`; app shell/lifecycle code lives beside it.
- The current primary experience is implemented in `src/MuscleForge.Mobile/Views/RevampedPage.cs`. It is an early prototype with inline page, interaction, and local training-data logic. Keep changes consistent with the existing architecture unless the task calls for a deliberate refactor.
- Exercise catalog initialization, SQLite storage, filtering, and source metadata live in `src/MuscleForge.Mobile/Services/ExerciseCatalog.cs`. The bundled catalog and its license are under `Resources/Raw`.
- Shared build properties and package versions are managed by `Directory.Build.props`, `Directory.Packages.props`, and `global.json`. Preserve the locked dependency workflow and avoid introducing unnecessary packages.
- The bundled Manrope fonts and their license are under `Resources/Fonts`. Use the registered font aliases and existing visual language when adding UI.

## Product and implementation guidance

- Preserve a useful offline experience. The exercise catalog is bundled and imported locally; exercise images may require network access and can be absent. Handle unavailable images gracefully.
- Keep workout logging responsive and protect user-entered session data from accidental loss. Persist changes using the app's existing local storage patterns unless a task explicitly introduces a new storage design.
- Treat saved routines and an active workout as separate concepts: adding an exercise to an active session must not silently edit a saved routine.
- Do not add sign-in, remote APIs, analytics, social-service integration, or cloud persistence unless explicitly requested.
- Follow Android and MAUI lifecycle conventions. Avoid blocking the UI thread for database, file, or network work; handle cancellation and errors in a user-appropriate way.
- Keep UI accessible: provide meaningful labels for controls, adequate touch targets, readable contrast, and sensible behavior with the Android back button and keyboard.
- Preserve upstream catalog attribution, pinned source revision, and license notices when touching bundled exercise data.
- Keep code focused and idiomatic C#. Prefer small, understandable changes that fit the existing project over broad rewrites.

## Build and verification

- The documented build prerequisites and commands are in `README.md`. The main project is `src/MuscleForge.Mobile/MuscleForge.Mobile.csproj`.
- For code changes, build the Android project when the configured .NET and Android toolchains are available. If they are unavailable, report that limitation instead of claiming verification.
- Add or update automated tests when behavior is testable and the task warrants them. Do not claim a behavior is tested unless it was actually exercised.
- If a task produces a new APK, update `MuscleForge.apk` in Google Drive at `/projects/muscle-forge` with the final signed APK before marking the task complete. Verify the upload and include its Drive link in the final response.
- Do not commit generated `bin/` or `obj/` output.
