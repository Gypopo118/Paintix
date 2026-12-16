# Paintix

Простой графический редактор для Windows 11. Один файл `Paintix.exe`, без установки и распаковки.

- Требования и план: [docs/SPEC.md](docs/SPEC.md)
- `src/Paintix.Core` — логика: документ, объекты, отмена, инструменты. Не зависит от Windows.
- `src/Paintix.App` — окно, отрисовка, файлы, буфер обмена, печать.
- `tests/Paintix.Tests` — автотесты логики.

## Сборка

Нужен [.NET SDK 10](https://dotnet.microsoft.com/download). Он нужен только для сборки, для запуска — нет.

```
dotnet test tests/Paintix.Tests
dotnet build src/Paintix.App -c Release -o out
```

Готовый файл: `out/Paintix.exe`.

Для сборки на GitHub положите файл `build.yml` в папку `.github/workflows`. После этого сборка запускается сама при каждом изменении в ветке `main`: вкладка Actions, последний запуск, файл `Paintix`. Метка вида `v1.0` дополнительно создаёт выпуск с .exe.
