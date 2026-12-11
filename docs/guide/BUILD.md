# Сборка

Требуется .NET SDK 10.

```sh
dotnet restore Dawntoll.slnx
dotnet run --project Dawntoll.Tests
dotnet run --project Dawntoll.Web -- --urls http://localhost:5173
dotnet publish Dawntoll.Web -c Release -o artifacts/publish
```

Статический сайт находится в `artifacts/publish/wwwroot`. Требуется HTTPS или localhost. C# выполняется в браузере через .NET WebAssembly runtime.

## Структура

- `Dawntoll.Core` содержит протокол экипажа, восстановление, симуляцию, сетевые изменения и сверку мира по участкам.
- `Dawntoll.Web` содержит Blazor-интерфейс, обработку состояний WebRTC и управление игровой сессией.
- `Dawntoll.Web/Rendering` описывает геометрию, материалы, камеру, шейдеры и инстансинг на C#. Модули в `wwwroot` связывают клиент с WebGL, устройствами ввода, хранилищем и WebRTC.
- `Dawntoll.Tests` проверяет протокол, экипаж, восстановление, игровой цикл и синхронизацию.

## Релиз

После пуша тега `v*` GitHub Actions запускает тесты и прикрепляет к GitHub Release три файла.

| Файл | Содержимое |
|---|---|
| `dawntoll-<тег>.zip` | Статический сайт, лицензия и файл `.nojekyll` |
| `dawntoll-signal-linux-x64` | Исполняемый файл сервера для Linux x64 со встроенным .NET runtime |
| `dawntoll-signal-win-x64.exe` | Исполняемый файл сервера для Windows x64 со встроенным .NET runtime |

Сайт также публикуется на GitHub Pages. Отдельная сборка сохраняет `dawntoll-linux-x64.tar.gz` в артефактах GitHub Actions. В архив входят сервер для Linux x64, сайт в `wwwroot`, инструкция и лицензия. Для режима `game` с локальным TURN на Linux установите coturn. [Запуск сервера](SERVER.md)
