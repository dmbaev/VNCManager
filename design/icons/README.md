# VNC Manager — иконки

Утверждённый исходник (Agent Store / media): `vnc-app-icon.jpg`.

```powershell
.\tools\Prepare-IconMasters.ps1
.\tools\Build-Icons.ps1
```

`Prepare-IconMasters.ps1` берёт `vnc-app-icon.jpg`, вырезает mockup-padding вокруг синего squircle и масштабирует его на ~95% холста 1024 (`-FillPercent 95`) → одинаковые `app-master.png` и `tray-master.png`.

`Build-Icons.ps1`:

- `app.ico` — 16…256 px
- `tray-light` / `tray-dark` — тот же squircle, уменьшенный до 16…64 px
- `tray-error` / `tray-update` — тот же силуэт, перекраска для статуса

Отдельный `vnc-tray-icon.jpg` больше не используется.
