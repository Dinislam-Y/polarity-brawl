# Polarity Brawl

A 3D physics-based black-hole arena game built with **Unity 6 (`6000.3.22f1`)** and **Universal Render Pipeline (URP)**, targeting WebGL, Android (ARMv7 + ARM64 IL2CPP), and iOS.

> **Note on repository scope:** This public repository contains the project's original C# runtime, editor tooling, shaders, WebGL platform bridges, EditMode/PlayMode tests, and Python/Node/Swift automation tooling. Third-party Unity Asset Store 3D environment/character packs and non-redistributable audio assets are excluded in compliance with their respective licenses.

---

## Architecture & Repository Layout

```text
.
├── UnityProject/
│   ├── Assets/
│   │   ├── Plugins/WebGL/          # JSlib bridges for WebGL platform, ghost battles & publication
│   │   └── PolarityBrawl/
│   │       ├── Core/               # Core domain models and shared abstractions
│   │       ├── Runtime/            # Gameplay, black-hole physics, AI, camera, HUD, campaign & audio
│   │       ├── Editor/             # Level/campaign bakers, workshop & visual map admin tools
│   │       ├── Authoring/          # Authoring data & level setup helpers
│   │       ├── Physics/            # Physics configuration & collision helpers
│   │       ├── Shaders/            # Custom URP shaders
│   │       ├── Diagnostics/        # Runtime diagnostics & telemetry hooks
│   │       ├── Tests/              # Unity EditMode & PlayMode test suites
│   │       ├── Art/Project/Fonts/  # Atkinson Hyperlegible (SIL OFL 1.1)
│   │       └── Audio/ThirdParty/Kenney/ # CC0 interface SFX
│   ├── Packages/                   # Unity Package Manager manifest & lock
│   └── ProjectSettings/            # Unity project & build settings
├── tools/
│   ├── unity_test_orchestrator/    # Automated Unity batchmode test runner, NUnit parser & differential verifier
│   ├── blender/                    # Blender asset pipeline & validation scripts
│   └── *.py, *.mjs, *.swift        # Build validation, archive checks & UI verification scripts
└── tests/                          # Python unit tests for the test orchestrator & tooling
```

---

## Key Features

- **Physics-Driven Black-Hole Mechanics:** Dynamic capture lifecycle, mass/scale progression, rim/throat physics, and deterministic level authoring.
- **Cross-Platform Ready:**
  - **WebGL:** Custom `.jslib` bridges (`PB_PlatformBridge`, `PB_GhostBattleBridge`, `PB_PublicationBridge`, `PB_RcAcceptanceBridge`).
  - **Mobile (Android & iOS):** IL2CPP ARMv7 + ARM64 configuration and automatic system-language localization (`en`/`ru`) with persistent player preferences.
- **Automated Unity Test Orchestrator (`tools/unity_test_orchestrator`):**
  - Runs Unity EditMode/PlayMode suites in headless `-batchmode`, parses NUnit XML results, supervises processes, and supports differential verification.
  - Covered by Python unit tests in `tests/tooling/unity_test_orchestrator/`.

---

## Running Tooling Tests

Python tooling tests can be run directly with `pytest` or `unittest`:

```bash
python3 -m unittest discover -s tests/tooling/unity_test_orchestrator
```

To open the Unity project locally, install **Unity `6000.3.22f1`** and open `UnityProject/` (you will need to supply your own 3D environment/prop assets if scenes reference excluded Asset Store packs).

---

## Third-Party Attributions (Included Assets)

- **Atkinson Hyperlegible Font** by Braille Institute of America, Inc. — [SIL Open Font License 1.1](UnityProject/Assets/PolarityBrawl/Art/Project/Fonts/OFL.txt)
- **Interface Sounds (`bong_001.ogg`)** by Kenney — [CC0 1.0 Universal](UnityProject/Assets/PolarityBrawl/Audio/ThirdParty/Kenney/License.txt)

---

## License

The original source code and tooling in this repository are licensed under the [MIT License](LICENSE).
