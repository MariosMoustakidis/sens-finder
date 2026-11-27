# SensFinder

SensFinder is a Unity aim trainer that finds your best sensitivity for **Counter-Strike 2** and **Valorant**. It measures *how* you miss: whether you overshoot, undershoot or trail behind targets. Then it adjusts the sensitivity for you.

Nothing hooks into or reads either game. The trainer copies each game's rotation math and default FOV, so a value tuned here feels the same in-game:

| Game | Degrees per count at sens 1 | FOV |
|---|---|---|
| CS2 | 0.022 | 90° horizontal measured at 4:3, which is 73.74° vertical |
| Valorant | 0.07 | 103° horizontal at 16:9, which is 70.53° vertical |

## Getting it running

1. Install **Unity Hub** and the **Unity 6 LTS** editor (Windows build support is included by default).
2. In Unity Hub, choose **Add > Add project from disk** and pick this folder. Unity generates `Library/`, `ProjectSettings/` and the `.meta` files on first open.
3. If Unity asks to *enable the new input backends*, click **Yes** (Unity restarts). If it doesn't ask, set **Edit > Project Settings > Player > Active Input Handling** to *Input System Package (New)* or *Both*.
4. Open any scene (the default `SampleScene` is fine) and press **Play**. The app builds the range itself through `Bootstrap.cs`.
5. For the real thing, choose **SensFinder > Build Windows** from the menu bar. That writes `Build/SensFinder/SensFinder.exe`, a full-screen game at your native resolution that runs uncapped with VSync off. Its input latency is lower than Play mode in the editor. The script is `Assets/Editor/SensFinderBuild.cs`, and its header comment shows how to run the same build from the command line.

## How a session works

1. **Setup**: pick your game and enter your DPI and current in-game sensitivity. These are converted to cm/360, the unit everything is tuned in.
2. **Calibration check** (optional, recommended once):
   - The 360 check confirms one full turn equals the expected cm/360.
   - The DPI check, moving the mouse 10 cm along a ruler, shows your mouse's *real* DPI, which often differs from what's printed on it.
3. **Measuring rounds (Phase A)**: flicks, micro-adjustments and tracking.
   - For each flick, the analyzer finds the first fast movement and checks where it landed relative to the target. Landing past the target means overshoot (sensitivity too fast). Landing short means undershoot (too slow).
   - Consistent bias across the round changes sensitivity by a damped step, at most ±15%. Random scatter does not change it: that's a consistency issue, and the app says so.
4. **Comparison blocks (Phase B)**: people adapt to whatever sensitivity they just played, so over/undershoot alone keeps chasing your old value.
   - Phase B plays three candidates (-15%, current, +15%) in shuffled blind blocks.
   - It scores hit rate, time-to-kill, micro-adjust error and tracking on-target time.
   - It fits a parabola to the scores to find the peak, then narrows to ±7% and repeats until the value stops moving.
5. **Results**:
   - your final cm/360
   - exact CS2 and Valorant values at your DPI, with copy buttons
   - a chart of over/undershoot by flick distance
   - plain-language diagnostics, for example "you overshoot long flicks but undershoot small ones", or a left vs right difference
   - a CSV export of every trial

Results and history live in Unity's `persistentDataPath`, which is `%USERPROFILE%\AppData\LocalLow\DefaultCompany\SensFinder\` once the build script has set the product name. Changing the company or product name in Player settings changes that path.

Controls: **Space** starts a drill, **Esc** stops and restarts the current drill, **R** resets the counters on the calibration screen.

## Project layout

```
Assets/Scripts/Core/       engine-free C#: math, drills, analysis, tuner (no UnityEngine references)
  SensMath.cs              cm/360 <-> sens, FOV conversion, eDPI
  GameProfile.cs           CS2 / Valorant yaw, FOV, rounding, how to apply
  Drills.cs                flick, micro and tracking target logic + drill line-ups
  Analysis.cs              primary-submovement and tracking analyzers, round reports
  SensTuner.cs             Phase A bias search, Phase B bracket comparison, diagnostics
  CsvExport.cs
Assets/Scripts/Runtime/    Unity: raw-input mouse look, arena, IMGUI screens, storage
Assets/Tests/EditMode/     NUnit tests (run in Unity's Test Runner, or with dotnet below)
tools/CoreTests/           a .NET test project that compiles Core + tests without Unity
```

## Tests

- In Unity: **Window > General > Test Runner > EditMode > Run All**.
- Without Unity (needs the .NET 8 SDK):

  ```powershell
  dotnet test tools/CoreTests
  ```

- On GitHub: `.github/workflows/core-tests.yml` runs the same `dotnet test` on every push and pull request. It needs no Unity license. Results show on the repository's **Actions** tab.

The tests cover:
- the conversion math against known values (e.g. CS2 1.0 at 800 DPI is 51.95 cm/360)
- the analyzers on synthetic flicks with a known overshoot, and on tracking runs with a known delay
- the drills' lifecycle
- a simulated player with a hidden "ideal" sensitivity that the tuner must find, including one who has fully adapted to a wrong sensitivity

## Notes and limits

- Mouse input comes from the Input System's raw delta (WM_INPUT on Windows), so Windows pointer speed and "Enhance pointer precision" don't apply. In-game, use raw input (CS2 always does; in Valorant keep *Raw Input Buffer* on).
- The trainer matches each game's *default* FOV. Scoped sensitivity isn't tuned.
- Direction differences, like undershooting only to the left, are reported but can't be fixed with one in-game sensitivity. Directional-DPI mice such as Corsair's Sabre v3 Pro PureVector correct this in the mouse's firmware.
