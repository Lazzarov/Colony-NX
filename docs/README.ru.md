<p align="center">
  <picture>
    <source media="(prefers-color-scheme: dark)" srcset="../media/colony-nx-dark.svg">
    <img src="../media/colony-nx-light.svg" alt="Colony-NX" width="360">
  </picture>
</p>

<p align="center">
  <strong>Неофициальный порт RimWorld для Nintendo Switch</strong><br>
  Игра работает прямо на консоли. Управляйте колонией с геймпада или касаниями.
</p>

<p align="center">
  <a href="#скачать"><img src="../media/download-ru.svg" alt="Скачать Colony-NX" width="250"></a>
</p>

<p align="center">
  <a href="https://github.com/Lazzarov/Colony-NX/releases/tag/v0.20.26-beta.5">Beta 5 · 0.20.26</a> &nbsp;·&nbsp;
  <a href="#установка">Установка</a> &nbsp;·&nbsp;
  <a href="#управление">Управление</a> &nbsp;·&nbsp;
  <a href="../README.md">English</a>
</p>

**Нужна своя копия RimWorld 1.7.5041 rev1065 или 1.7.5021 rev1365 из Steam.** Сборщик работает на Windows, macOS и Linux. На macOS можно выбрать папку Steam `RimWorld` или пакет `RimWorld.app`. Игры и дополнений в комплекте нет.

[![Три поселенца и первое картофельное поле на Nintendo Switch](../media/colony.png)](../media/colony.png)

<p align="center">
  <a href="../media/menu.png"><img src="../media/menu.png" alt="Главное меню на Switch" width="49%"></a>
  <a href="../media/quick-access.png"><img src="../media/quick-access.png" alt="Быстрый доступ с геймпада" width="49%"></a><br>
  <sub>Кадры со Switch в разрешении 1280 × 720, снятые во время разработки.</sub>
</p>

## Скачать

| Система | Приложение | CLI |
| --- | --- | --- |
| Windows x64 | [EXE](https://github.com/Lazzarov/Colony-NX/releases/download/v0.20.26-beta.5/Colony-NX-Installer.exe) | [ZIP](https://github.com/Lazzarov/Colony-NX/releases/download/v0.20.26-beta.5/Colony-NX-CLI-win-x64.zip) |
| macOS · Apple Silicon | [DMG](https://github.com/Lazzarov/Colony-NX/releases/download/v0.20.26-beta.5/Colony-NX-osx-arm64.dmg) | [tar.gz](https://github.com/Lazzarov/Colony-NX/releases/download/v0.20.26-beta.5/Colony-NX-CLI-osx-arm64.tar.gz) |
| macOS · Intel | [DMG](https://github.com/Lazzarov/Colony-NX/releases/download/v0.20.26-beta.5/Colony-NX-osx-x64.dmg) | [tar.gz](https://github.com/Lazzarov/Colony-NX/releases/download/v0.20.26-beta.5/Colony-NX-CLI-osx-x64.tar.gz) |
| Linux x64 | [tar.gz](https://github.com/Lazzarov/Colony-NX/releases/download/v0.20.26-beta.5/Colony-NX-linux-x64.tar.gz) | [tar.gz](https://github.com/Lazzarov/Colony-NX/releases/download/v0.20.26-beta.5/Colony-NX-CLI-linux-x64.tar.gz) |
| Linux ARM64 | [tar.gz](https://github.com/Lazzarov/Colony-NX/releases/download/v0.20.26-beta.5/Colony-NX-linux-arm64.tar.gz) | [tar.gz](https://github.com/Lazzarov/Colony-NX/releases/download/v0.20.26-beta.5/Colony-NX-CLI-linux-arm64.tar.gz) |

На macOS откройте DMG и перетащите **Colony-NX** в **Applications**. Приложение подписано ad-hoc и не проходило нотарификацию Apple, поэтому при первом запуске macOS может показать **Открыть всё равно**. На Linux распакуйте архив и запустите `Colony-NX`. Чтобы добавить ярлык в меню приложений, можно выполнить `./install-desktop.sh`.

[Команды CLI](BUILD.md#command-line) · [Контрольные суммы](https://github.com/Lazzarov/Colony-NX/releases/download/v0.20.26-beta.5/SHA256SUMS)

## Установка

Понадобятся Switch с поддержкой homebrew, DBI для установки ярлыка и около 1 ГБ свободного места на microSD. Если вы обновляетесь, сначала сделайте резервную копию `/switch/RimWorld-NX/User/`.

1. Откройте сборщик и выберите папку Steam `RimWorld`. Сборщик ищет игру в библиотеках Steam и запоминает путь после успешной сборки. На macOS файлы автоматически читаются из `RimWorld.app/Contents/MacOS`.
2. Укажите имя нового архива и нажмите **Создать ZIP**. После проверки выберите **Открыть папку**. Исходная игра и старые архивы останутся на месте.
3. Распакуйте ZIP **в корень microSD**. Объедините папку `switch` с уже существующей. Сохраните папку `User`, если она есть.
4. В DBI выберите `RimWorld.nsp` и нажмите **X → Install**. Если ярлык Colony-NX уже установлен, этот шаг можно пропустить. Запустите **RimWorld** из меню HOME. При первом запуске загрузка может занять около двух минут.

Новые профили запускаются на английском. В главном меню можно выбрать русский или другой доступный перевод.

<details>
<summary><strong>Как должны лежать файлы на карте?</strong></summary>

```text
microSD/
├── RimWorld.nsp
└── switch/
    └── RimWorld-NX/
        ├── RimWorld.nro
        ├── licenses/
        └── <build-id>/
```

NSP добавляет ярлык в HOME. Он открывает `/switch/RimWorld-NX/RimWorld.nro`, поэтому оставьте сгенерированную папку с данными на карте. Можно запустить NRO через hbmenu в **Application Mode**. В режиме апплета через Альбом игре не хватит памяти.

</details>

## Управление

Нажмите **правый стик**, чтобы открыть быстрый доступ. Там можно перейти к делам колонии, переназначить кнопки, настроить чувствительность и посмотреть частоту кадров. **L / R** переключают вкладки.

| Кнопки | Действие |
| --- | --- |
| Левый стик | Камера или прокрутка списка. Удерживайте стик нажатым для точного движения курсора. |
| Правый стик | Курсор. Нажатие открывает быстрый доступ. |
| A / Y / B | Выбрать или выделить рамкой / отдать приказ / вернуться |
| X / L + X | Проекты или ввод текста / боевой режим выбранных поселенцев |
| L / R | Предыдущий / следующий поселенец |
| ZL / ZR | Приблизить / отдалить, прокрутить список |
| Крестовина | Вверх и вниз меняют скорость, влево и вправо поворачивают постройку. |
| − / + | Пауза / меню игры |

<details>
<summary><strong>Групповые приказы и сенсорное управление</strong></summary>

- **L + A** добавляет поселенца к выделению. **L + Y** ставит приказ в очередь. При выборе пункта в контекстном меню продолжайте удерживать **L**.
- Коснитесь экрана для выбора, удерживайте палец для действий. Потяните пальцем, чтобы выделить область или прокрутить список. Двумя пальцами можно двигать карту и менять масштаб. Жесты двумя пальцами ещё требуют проверки на консоли.

</details>

## Beta 4

Теперь поддерживаются **RimWorld 1.7.5041 rev1065** и **1.7.5021 rev1365**. Если Steam обновил игру, откройте новый сборщик и нажмите **Пересобрать**. Программа проверит файлы и создаст отдельный архив. Прежний ZIP можно сохранить.

Порт реже обращается к microSD за мелкими фрагментами данных. Путь к NRO не изменился, старый ярлык HOME можно оставить. Рядом с ним оставьте папку с идентификатором сборки.

Нажмите **правый стик → Экран** и выберите масштаб интерфейса от **100 до 150%** с шагом в 10%. Нажмите **Применить** и подтвердите выбор в течение 10 секунд. Чтобы вернуть прежний масштаб, нажмите **B** или дождитесь конца отсчёта. Главное меню подстраивается под размер текста.

На той же вкладке можно включить счётчик кадров и выбрать лимит 30 или 60 FPS. По умолчанию выбрано 60 FPS. Реальная частота кадров зависит от карты и колонии. В Beta 4 доступна базовая игра без DLC, Steam и Мастерской.

<details>
<summary><strong>Сохранения, обновление и решение проблем</strong></summary>

- Перед обновлением сделайте копию `/switch/RimWorld-NX/User/`. Сохранения лежат в `User/1.7/Saves/`.
- **Установщик отклонил файл.** Сверьте номер сборки в `Version.txt`. Проверьте целостность файлов в магазине, где купили игру.
- **Сразу возвращает в HOME.** Проверьте расположение файлов по схеме выше. Лишняя папка вокруг `switch/` помешает запуску.
- **Долгая первая загрузка.** Дайте игре время проверить файлы и создать кеш. Для запуска нужны и ярлык, и папка с данными на карте.

</details>

[Сообщить об ошибке](https://github.com/Lazzarov/Colony-NX/issues/new). Укажите версию игры, модель консоли и шаги, после которых возникает проблема. Не прикладывайте личный ZIP, сохранения и файлы игры.

## Поддержать разработку

[Поддержать мои open-source проекты на Lava.top](https://app.lava.top/lazar0v?tabId=donate)

- [Разовый донат](https://app.lava.top/lazar0v?tabId=donate)
- [Supporter — $5 в месяц](https://app.lava.top/products/1724de33-371c-4e2d-a1a9-51489ef63fcc/ba97919c-b43d-44ea-aee5-144ec3a8b4ef)
- [Builder — $10 в месяц](https://app.lava.top/products/1724de33-371c-4e2d-a1a9-51489ef63fcc/6fd55da5-6818-418d-8a29-42f6df74c23f)
- [Maintainer — $25 в месяц](https://app.lava.top/products/1724de33-371c-4e2d-a1a9-51489ef63fcc/9d84f39a-dee8-46c0-9149-fc775f4d5950)

Донаты помогают оплачивать оборудование, тестирование и время разработки. Поддержка добровольная и не покупает доступ к закрытым сборкам, игровым файлам, DLC, приоритетной поддержке или гарантированным функциям. Colony-NX и другие мои проекты независимы и неофициальны.

## Авторы

Автор порта — **Lazar0v**. Спасибо командам [dotnet-switch](https://github.com/pixelomer/dotnet-switch), [Mesa для Switch](https://github.com/danfromtico/mesa-switch), [libnx](https://github.com/switchbrew/libnx), [sphaira](https://github.com/ITotalJustice/sphaira) и [nx-hbloader](https://github.com/switchbrew/nx-hbloader).

[Сборка установщика](BUILD.md) · [Лицензии компонентов](../licenses/) · [Лицензионное соглашение RimWorld](https://rimworldgame.com/eula/)

<sub>Portions of the materials used to create this content/mod are trademarks and/or copyrighted works of Ludeon Studios Inc. All rights reserved by Ludeon. This content/mod is not official and is not endorsed by Ludeon.</sub>
