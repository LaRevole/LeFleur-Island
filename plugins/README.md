# LeFleur Island — Плагины (`manifest.json`)

Плагины работают прямо внутри **LeFleur Island**: откройте **Настройки → ПЛАГИНЫ** и включите тумблер. LFI сам поднимет внутренний локальный мост (`127.0.0.1`), запустит процесс плагина без окна консоли, передаст настройки и корректно остановит его при выключении или закрытии острова.

- Если ни один плагин не включён (и ручной режим API выключен), нагрузка **0%**.
- Если плагин упадёт, сам остров продолжит работать как ни в чём не бывало.
- Можно установить любой сторонний плагин в `.zip` кнопкой **«Установить .zip…»** или просто скопировать папку в `%APPDATA%\DynamicIsland\plugins\`.

## Структура плагина (на любом языке)

```text
my-plugin/
  manifest.json
  main.py   (или main.ps1 / main.js / my-plugin.exe)
```

Пример `manifest.json`:
```json
{
  "id": "my-plugin",
  "name": "Мой плагин",
  "description": "Короткое описание",
  "version": "1.0.0",
  "author": "You",
  "runtime": "python",
  "entry": "main.py",
  "pills": ["my-plugin"],
  "settings": [
    { "key": "interval", "label": "Интервал (сек)", "type": "number", "arg": "--interval", "default": 10, "min": 2, "max": 300 },
    { "key": "verbose", "label": "Подробный режим", "type": "bool", "arg": "--verbose", "default": false }
  ]
}
```

LFI автоматически передаёт переменные окружения:
- `LFI_API_URL` (например, `http://127.0.0.1:29342`)
- `LFI_API_TOKEN` (Bearer-токен)
- `LFI_PLUGIN_ID`
- `LFI_DATA_DIR` (личная папка данных плагина в `%APPDATA%\DynamicIsland\plugins-data\<id>`)

## Эндпоинты (v1)

- `GET /api/v1/health` — проверка доступности.
- `GET /api/v1/state` — read-only состояние острова.
- `POST /api/v1/pill` — live-пилюля (`id`, `text`, `icon`, `color`, `progress`, `ttlSeconds`, `priority`, `url`, `tab`).
- `DELETE /api/v1/pill/{id}` — удалить пилюлю.
- `POST /api/v1/toast` — уведомление (`id`, `title`, `text`, `icon`, `color`, `durationMs`, `keep`, `url`, `tab`).
