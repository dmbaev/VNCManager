# VNC Manager — концепция иконки

Утверждённые исходники 1.10.0 (Agent Store / media):

- `vnc-app-icon.jpg` — iOS-style синий squircle с белым монитором (макет на бумажном фоне).
- `vnc-tray-icon.jpg` — компактный синий монитор без зелёного бейджа (на checker-фоне).

Подготовка и сборка:

```powershell
.\tools\Prepare-IconMasters.ps1
.\tools\Build-Icons.ps1
```

`Prepare-IconMasters.ps1` вырезает фон макетов и пишет:

- `app-master.png` — иконка приложения 1024×1024 с прозрачными углами.
- `tray-master.png` — силуэт монитора 1024×1024 на прозрачном фоне.

`Build-Icons.ps1` упаковывает masters в ICO и PNG:

- `../../src/VncTray/Assets/app.ico` — 16, 20, 24, 32, 48, 64, 128, 256 px.
- `tray-light` / `tray-dark` / `tray-error` / `tray-update` — тот же силуэт, перекраска; размеры 16, 20, 24, 32, 40, 48, 64 px; превью в `export/`.
- Красный статус по-прежнему приоритетнее зелёного (обновление). Зелёный бейдж не рисуется — только перекраска всего значка.

Старые артефакты (liquid-glass concept, procedural outline tray) больше не используются как источник сборки.
