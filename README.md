# Forma Video Converter

Конвертер видео и аудио для Windows 10 и 11 x64 с русским интерфейсом. Извлекает звук из видео и меняет формат файлов. Поддерживает локальные файлы и ссылки на YouTube, VK Видео, Vimeo и другие сайты.

**[Скачать Portable ZIP](https://github.com/misha7win7/Forma-Video-Converter/releases/latest/download/Forma-Video-Converter-Portable-win-x64.zip)** · [Скачать обычный EXE](https://github.com/misha7win7/Forma-Video-Converter/releases/latest/download/Forma-Video-Converter.exe) · [Все версии](https://github.com/misha7win7/Forma-Video-Converter/releases) · [Инструкция](User-Guide.md)

![Окно Forma Video Converter Portable с выбором формата, битрейта и папки](docs/Forma-Video-Converter.png)

| | Portable ZIP | Обычный EXE |
|---|---|---|
| Запуск | Распакуйте архив целиком и откройте **Forma Video Converter Portable.exe** | Запустите **Forma-Video-Converter.exe** |
| Компоненты | Входят в архив | Загружаются с GitHub по запросу |
| Готовые файлы | Папка `Output` рядом с программой | Папка «Загрузки» |
| История и настройки | Папка `Data` рядом с программой | `%LOCALAPPDATA%\FormaVideo` |

## Как пользоваться

1. Вставьте ссылку на один ролик или перетащите файл в окно.
2. Выберите формат, качество и папку сохранения.
3. Нажмите **Конвертировать**, затем **Показать в папке**.

Для звука доступны **MP3, M4A, WAV и FLAC**, для видео — **MP4 и MKV**. Можно выбрать битрейт до 320 кбит/с или ограничить разрешение видео до 2160p. Программа сохраняет исходник и добавляет номер к имени, если файл уже существует.

Локальные файлы обрабатываются на компьютере. Работа по ссылке зависит от доступности сайта. Используйте материалы, которые разрешено скачивать и преобразовывать.

## Сборка и тестирование

Нужны Windows x64, .NET Framework 4.8 с WPF и PowerShell. В корне проекта выполните команды для сборки обеих версий и проверки ZIP.

```powershell
.\src\Pack.ps1
.\tests\Portable.ps1
```

Скрипт собирает обе версии в `dist`. Он проверяет контрольные суммы компонентов и при необходимости получает их с GitHub. Для повторной сборки выберите новую папку через `-Destination`. Тесты распаковывают архив, проверяют перенос настроек и преобразуют синтетический видеоролик из файла и по локальной HTTP-ссылке.

## Компоненты

Программа использует [FFmpeg и FFprobe](https://github.com/GyanD/codexffmpeg/releases/tag/9.1), [yt-dlp](https://github.com/yt-dlp/yt-dlp/releases/tag/2026.12.12) и [Deno](https://github.com/denoland/deno/releases/tag/v2.9.10). Тексты лицензий поставляемых компонентов находятся в папке `licenses` внутри Portable ZIP.
