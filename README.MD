<p align="center">
  <img src="src/VncTray/Assets/app.png" alt="VNC Manager" width="128" />
</p>

# VNC Manager 1.10.4

## English

Windows tray manager for ready VNC/RDP connection files (`.lnk`, `.vnc`, `.rdp`). It is **not** a VNC client and does not store passwords — it launches files through Windows shell associations.

- Nested folders, search, favorites, and recent connections in the tray menu
- Settings for refresh interval, exclusions, startup with Windows, and updates
- UI language: system (default), English, or Russian — stored in `settings.json`
- Optional updates from a `VNCManagerUpdate` subfolder next to your connections

**Requirements:** Windows 10 2004 (19041)+ / Windows 11, x64.

**Run:** copy the whole release folder and start `VNC Manager.exe` (not the EXE inside `app`). First launch opens settings; choose the connections folder and save.

**Build:**

```powershell
.\tools\Build-Release.ps1 -Version 1.10.4
```

**Repository:** https://github.com/dmbaev/VNCManager

---

## Русский

Менеджер готовых файлов подключений VNC/RDP (`.lnk`, `.vnc`, `.rdp`) в системном трее Windows. Это **не** VNC-клиент и не хранилище паролей — файлы запускаются через ассоциации Windows.

- Вложенные папки, поиск, избранное и недавние в меню трея
- Настройки интервала обновления, исключений, автозапуска и обновлений
- Язык интерфейса: системный (по умолчанию), английский или русский — в `settings.json`
- Опциональные обновления из подпапки `VNCManagerUpdate` рядом с подключениями

**Требования:** Windows 10 2004 (19041)+ / Windows 11, x64.

**Запуск:** перенесите всю папку сборки и запускайте `VNC Manager.exe` (не EXE внутри `app`). Первый запуск открывает настройки; укажите папку подключений и сохраните.

**Сборка:**

```powershell
.\tools\Build-Release.ps1 -Version 1.10.4
```

**Репозиторий:** https://github.com/dmbaev/VNCManager

---

### Settings language / Язык

In **Application → Language** choose System / English / Russian, then **Save settings**.

В **Приложение → Язык** выберите системный / English / Русский и нажмите **Сохранить настройки**.

Connection file names always stay as on disk.  
Имена файлов подключений всегда остаются как на диске.

---

### Updates / Обновления

**English.** Optional updates live in a `VNCManagerUpdate` subfolder next to the connections folder. The channel uses `version.json` (latest) and `releases.json` (history). Each package is a ZIP of the `app` folder with a SHA-256 checksum. The tray only offers an update after a successful check; the user must confirm install. The native launcher then swaps `app` atomically (with backup/rollback).

**Русский.** Опциональные обновления лежат в подпапке `VNCManagerUpdate` рядом с папкой подключений. Канал: `version.json` (актуальная версия) и `releases.json` (история). Пакет — ZIP папки `app` с контрольной суммой SHA-256. Трей предлагает обновление только после успешной проверки; установку подтверждает пользователь. Нативный загрузчик атомарно меняет `app` (с резервной копией и откатом).
