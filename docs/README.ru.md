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
  <a href="https://github.com/Lazzarov/Colony-NX/releases/download/v0.20.24-beta.2/Colony-NX-Installer.exe"><img src="../media/download-ru.svg" alt="Скачать установщик для Windows x64" width="250"></a>
</p>

<p align="center">
  <a href="https://github.com/Lazzarov/Colony-NX/releases/tag/v0.20.24-beta.2">Beta 2 · 0.20.24</a> &nbsp;·&nbsp;
  <a href="#установка">Установка</a> &nbsp;·&nbsp;
  <a href="#управление">Управление</a> &nbsp;·&nbsp;
  <a href="../README.md">English</a>
</p>

**Нужна своя копия RimWorld 1.7.5021 rev1365 для Windows.** Установщик соберёт личный ZIP на вашем ПК. В скачиваемом файле нет игры и дополнений.

[![Три поселенца и первое картофельное поле на Nintendo Switch](../media/colony.png)](../media/colony.png)

<p align="center">
  <a href="../media/menu.png"><img src="../media/menu.png" alt="Главное меню на Switch" width="49%"></a>
  <a href="../media/quick-access.png"><img src="../media/quick-access.png" alt="Быстрый доступ с геймпада" width="49%"></a><br>
  <sub>Кадры со Switch в разрешении 1280 × 720, снятые во время разработки.</sub>
</p>

## Установка

Понадобятся ПК с Windows x64, Switch с поддержкой homebrew и DBI, а также около 1 ГБ свободного места на microSD для игры, кеша и сохранений.

1. [Скачайте Colony-NX-Installer.exe](https://github.com/Lazzarov/Colony-NX/releases/download/v0.20.24-beta.2/Colony-NX-Installer.exe) и откройте его. Установщик сам проверит библиотеки Steam. Если игра не нашлась, выберите папку с `RimWorld.exe`.
2. Нажмите **Создать ZIP**. После проверки выберите **Показать в папке**. Исходные файлы игры останутся без изменений.
3. Распакуйте ZIP **в корень microSD**. Объедините папку `switch` с уже существующей. Сохраните папку `User`, если она есть.
4. В DBI выберите `RimWorld.nsp` и нажмите **X → Install**. Запустите **RimWorld** из меню HOME. При первом запуске загрузка может занять около двух минут.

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
        └── 34ba892-20261219T003234Z-game/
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

## Beta 2

На Switch можно создать мир, начать поселение, сохранить и загрузить игру. Доступна базовая игра без DLC, Steam и Мастерской. Проверка Beta 2 на ПК пройдена, аппаратный запуск именно этой сборки ещё ожидает проверки.

По умолчанию выбран лимит **60 FPS**, а для тяжёлых колоний можно выбрать **30 FPS**. Счётчик включается через **R3 → Экран**. Частота кадров Beta 2 на Switch ещё не измерялась.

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
