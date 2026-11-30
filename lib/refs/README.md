# Reference stubs

The DLLs in this folder are **stubs**: reference assemblies that contain only the public API signatures (type, method and field names) of the assemblies the plugin compiles against. Method bodies, game logic, scenes, text and other assets are not included, so nothing here can run or be used to play or rebuild the game. They exist only so the plugin can be compiled (for example on GitHub Actions) without the game installed.

- Generated from an installed copy of the game by `scripts/update-refs.ps1` (JetBrains Refasmer, `--omit-non-api-members`). The list of files is in `refs.txt`.
- Core Unity modules (`UnityEngine.*Module`) are not stored here: the build takes them from NuGet (`UnityEngine.Modules`).
- `Newtonsoft.Json` and `Ink-Libraries` are MIT-licensed libraries, also reduced to API signatures.
- "Am I Nima" and its assemblies belong to HO! Games. If you are the rights holder and want these stubs removed, open an issue.
