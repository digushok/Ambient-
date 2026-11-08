# AmbiHub

Программа для Windows 10/11, которая управляет фоновой подсветкой (Ambilight) по картинке на экране — сразу на нескольких устройствах:

- **Arduino** с прошивкой Adalight (например, `Gyver_Ambilight`) и адресной лентой WS2812 по USB;
- **WLED** на ESP32/ESP8266 по Wi-Fi — простая RGB-лента (одна зона) или адресная.

Возможности: редактор зон захвата, режимы (Ambilight, статичный цвет, эффекты, светомузыка, эффекты WLED), расчёт цвета зоны (средний, преобладающий, яркий, акцентный через k-means), сон ленты, гашение при выключении ПК, профили, горячие клавиши, трей.

Готовая программа для пользователей лежит в **[Releases](../../releases)**: архив с `AmbiHub.exe` и инструкцией. Устанавливать .NET не нужно.

## Где хранятся данные пользователя

Настройки и журнал хранятся в `%AppData%\AmbiHub` на компьютере пользователя (`settings.json`, `ambihub.log`). В репозиторий они не попадают: эта папка вне проекта.

## Выпуск новой версии

1. Внесите изменения в код.
2. В `version.json` увеличьте `version`, обновите `releaseDate` и добавьте запись в начало `changes`:
   - `1.1.0 → 1.1.1` — исправление ошибок;
   - `1.1.0 → 1.2.0` — новые возможности.
3. Обновите историю изменений: `python tools/release_notes.py --all > CHANGELOG.md`.
4. Закоммитьте и отправьте в `main`:

       git commit -am "Версия 1.1.1"
       git push

5. GitHub Actions увидит, что изменился `version.json`, и за несколько минут:
   - прогонит тесты;
   - соберёт `.exe` на Windows;
   - создаст метку `v1.1.1` и выложит архив в Releases.

   Если выпуск с этим номером уже есть, второй не создаётся.

Собрать `.exe` без выпуска можно так: Actions → «Сборка .exe» → Run workflow. Архив появится в артефактах сборки.

Номер версии программы берётся из `version.json` автоматически (`Directory.Build.props`) — больше его нигде менять не нужно.

## Разработка

Нужен .NET 8 SDK.

    dotnet build src/AmbiHub                                   # сборка (на Windows можно и запускать)
    dotnet test tests/AmbiHub.Tests                            # тесты логики (идут и на Linux)
    dotnet publish src/AmbiHub/AmbiHub.csproj -c Release -o dist   # один AmbiHub.exe в dist/

| Путь | Что внутри |
|---|---|
| `src/AmbiHub/Core/Engine.cs` | главный цикл: захват → цвет по режиму → обработка → отправка на ленты |
| `src/AmbiHub/Core/Models.cs` | модель настроек (формат `settings.json`) |
| `src/AmbiHub/Core/LedGeometry.cs` | раскладка диодов по периметру и зоны захвата |
| `src/AmbiHub/Core/ColorPipeline.cs` | обработка цвета: порог чёрного, насыщенность, баланс белого, гамма, яркость |
| `src/AmbiHub/Core/Services.cs` | горячие клавиши, автозапуск, профили |
| `src/AmbiHub/Capture/` | захват экрана (DXGI → Windows Graphics Capture → GDI), расчёт цвета зоны, акцентный цвет |
| `src/AmbiHub/Devices/` | Arduino (Adalight по COM-порту) и WLED (UDP DNRGB/DDP, JSON API, поиск в сети) |
| `src/AmbiHub/Effects/` | эффекты и светомузыка |
| `src/AmbiHub/Audio/` | захват звука ПК (WASAPI) и спектр |
| `src/AmbiHub/Views/`, `Controls/` | интерфейс (WPF, WPF-UI) |
| `tests/AmbiHub.Tests/` | тесты xUnit |
| `docs/Инструкция.txt` | инструкция для пользователя, кладётся в архив выпуска |
| `tools/release_notes.py` | описание выпуска и `CHANGELOG.md` из `version.json` |
| `version.json` | номер версии и история изменений |
