# Baseline git status (before cpp-operator-sdk work)

Branch: `feature-Dev`

## `git status --short`

```
 M src/Sz3D.Presentation.WPF/MainWindow.xaml
?? assets/
?? src/Sz3D.Presentation.WPF/Views/
```

## `git status --short -uall` (expanded untracked files)

```
 M src/Sz3D.Presentation.WPF/MainWindow.xaml
?? assets/text-pointcloud.ply
?? src/Sz3D.Presentation.WPF/Views/AxisGizmo.cs
```

## Pre-existing changes — DO NOT touch, revert, or commit

These belong to unrelated UI work (axis gizmo) or local data:

- `src/Sz3D.Presentation.WPF/MainWindow.xaml` (modified)
- `src/Sz3D.Presentation.WPF/Views/AxisGizmo.cs` (new, untracked)
- `assets/text-pointcloud.ply` (new, untracked; not in the expected list, treat as pre-existing user data)

When committing cpp-operator-sdk work, stage files explicitly by path; never use `git add -A` / `git add .`.
