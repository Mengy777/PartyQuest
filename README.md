# PartyQuest

Неофициальный прототип окружения House Party для автономных Meta Quest 3 и 3S на Unity и OpenXR.

## Окружение

Локальный импорт восстанавливает сетки, подмеши, UV, основные текстуры, карты нормалей, масок и свечения, а также запечённое освещение выбранных статических объектов. Для проверенной установки экспортировано 498 объектов и 7 атласов освещения.

Поддерживаются перемещение, поворот, телепортация и взаимодействие с частью дверей. Игровые сценарии, персонажи, звук и анимации не импортируются. Освещение и прозрачность приближены шейдером для Quest. Точное визуальное совпадение с HDRP и полнота всей сцены требуют проверки в гарнитуре.

## Подготовка

Нужны Unity 6000.3.29f1 с Android Build Support, SDK, NDK и OpenJDK, а также Python 3.10. Из корня проекта в PowerShell можно установить зависимости в папку проекта и экспортировать свою лицензированную установку.

```powershell
. .\tools\Unity-Environment.ps1
$env:PYTHONDONTWRITEBYTECODE = '1'
python -B -m pip install --no-compile --cache-dir .\.cache\pip --target .\.tools\python-libs 'UnityPy==1.21.3' 'imagecodecs==2025.3.30'
python -B .\tools\Export-GameMap.py --data 'D:\Games\0\House Party\HouseParty_Data'
python -B .\tools\Validate-GameMap.py
```

Импорт заменяет сгенерированную папку SceneV3 и файл house.bytes в Assets/LocalGame/Resources/PartyQuestMap. Все эти данные исключены из Git. Для другой версии игры результаты могут отличаться.

Если загрузка пакетов Unity зависает, tools/Install-LocalUnityPackages.ps1 устанавливает проверенные версии пакетов локально в Packages.

## Сборка

```powershell
.\tools\Build-Quest.ps1 -UnityPath 'H:\Tools\Unity\6000.3.29f1\Editor\Unity.exe'
```

APK сохраняется в Builds/PartyQuest.apk. Кэши и журналы сборки размещаются в .cache. Для одной настройки добавьте -ConfigureOnly, для сборки без отдельного этапа настройки добавьте -BuildOnly.

В версии 1.1 при успешной загрузке карты на восемь секунд появляется отметка «PartyQuest 1.1 Textured house». При ошибке загрузки приложение показывает сообщение и пишет причину в журнал Unity.

Если упаковка Gradle задерживается, можно экспортировать Android-проект через метод PartyQuest.Editor.ProjectSetup.ExportQuestProject в Unity. Скрипты tools/Compile-QuestExport.ps1 и tools/Pack-QuestExport.py позволяют собрать IL2CPP и упаковать экспорт с существующим APK той же конфигурации Android. Упаковка требует локального ключа подписи и инструментов Android SDK.

В редакторе доступны PartyQuest > Configure project и PartyQuest > Build Quest APK. Без гарнитуры доступны WASD, обзор правой кнопкой мыши и E для двери.

## Публикация

Публичный репозиторий содержит исходники проекта. Игровые ресурсы, локальная карта, APK, ключи и кэши остаются вне Git.
