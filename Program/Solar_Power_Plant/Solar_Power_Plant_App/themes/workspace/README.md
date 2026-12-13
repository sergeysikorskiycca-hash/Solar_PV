# WORKSPACE_THEME — палитра энергетической сцены

Источник: `colors.json` в этом каталоге. Каждый ключ применяется к соответствующей части SVG. Числовые параметры оформления находятся отдельно в корневом `Styles/styles.json`.

| Ключ | Значение | Назначение и потребители |
|---|---|---|
| `shadow.color` | `#102b4c` | Цвет теней дома, панелей, инвертора и аккумулятора |
| `background.canvas` | `#00000000` | Прозрачная подложка холста |
| `background.sky.top` | `#8bd4ff` | Верх неба |
| `background.sky.bottom` | `#e6f7ff` | Нижняя часть градиента неба |
| `background.sun.core` | `#ffd84c` | Центральная часть солнца |
| `background.sun.glow` | `#ffe783` | Свечение солнца |
| `background.sun.glow-opacity` | `0.25` | Прозрачность свечения солнца |
| `background.grass.top` | `#a8d96a` | Верхняя часть травяного холма |
| `background.grass.bottom` | `#4b9b32` | Нижняя часть травяного холма |
| `background.horizon` | `#d4ef9a` | Линия горизонта |
| `background.horizon-opacity` | `0.8` | Прозрачность линии горизонта |
| `house.wall` | `#f3eee3` | Стены дома |
| `house.outline` | `#44586a` | Контур дома |
| `house.roof` | `#bd4c24` | Крыша |
| `house.roof-outline` | `#71321d` | Контур крыши |
| `house.roof-highlight` | `#e77836` | Светлая линия крыши |
| `house.window-lit` | `#ffdc8c` | Светлое окно |
| `house.window-frame` | `#654a2b` | Рама окна и двери |
| `house.door` | `#a85b2a` | Дверь |
| `house.door-outline` | `#57351f` | Контур двери |
| `house.door-handle` | `#ffe28a` | Ручка двери |
| `house.window-blue` | `#aee3ff` | Голубое окно |
| `house.window-cross` | `#ffffff` | Перекладины окна |
| `house.wall-detail` | `#e8e4da` | Светлая деталь стены |
| `house.detail-outline` | `#64717b` | Контур детали стены |
| `solar_panel_1.frame` | `#073e86` | Основа первого массива панелей |
| `solar_panel_1.border` | `#e4f5ff` | Рамка первого массива |
| `solar_panel_1.cell-grid` | `#7fc8ff` | Сетка ячеек первого массива |
| `solar_panel_1.support` | `#4b5661` | Опоры первого массива |
| `solar_panel_2.frame` | `#073e86` | Основа второго массива панелей |
| `solar_panel_2.border` | `#e4f5ff` | Рамка второго массива |
| `solar_panel_2.cell-grid` | `#7fc8ff` | Сетка ячеек второго массива |
| `solar_panel_2.support` | `#4b5661` | Опоры второго массива |
| `grid.structure` | `#344d61` | Металлическая опора электросети |
| `grid.wire` | `#263f55` | Линии подключения электросети |
| `inverter.body.top` | `#f9fbfd` | Верх корпуса инвертора |
| `inverter.body.bottom` | `#8b9baa` | Нижняя часть градиента корпуса |
| `inverter.outline` | `#465767` | Контур корпуса инвертора |
| `inverter.screen.frame` | `#172a3b` | Рамка экрана |
| `inverter.screen.outline` | `#65798a` | Контур экрана |
| `inverter.screen.background` | `#10395a` | Фон экрана |
| `inverter.indicator` | `#21e879` | Световой индикатор инвертора |
| `inverter.screw` | `#d7e0e7` | Головки крепёжных винтов |
| `inverter.screw-outline` | `#35495a` | Контур винтов |
| `battery.status-indicator` | `#20db35` | Индикатор состояния аккумулятора |
| `battery.status-outline` | `#b8ffb8` | Контур индикатора аккумулятора |
| `battery.body` | `#263746` | Наружный корпус аккумулятора |
| `battery.outline` | `#111d27` | Контур корпуса аккумулятора |
| `battery.surface.top` | `#f9fbfd` | Верх градиента внутренней поверхности |
| `battery.surface.bottom` | `#8b9baa` | Низ градиента внутренней поверхности |
| `battery.surface-outline` | `#566879` | Контур внутренней поверхности |
| `battery.positive-terminal` | `#df2626` | Положительная клемма |
| `battery.positive-outline` | `#6e1717` | Контур положительной клеммы |
| `battery.negative-terminal` | `#087bdb` | Отрицательная клемма |
| `battery.negative-outline` | `#16456e` | Контур отрицательной клеммы |
| `battery.display` | `#e8eef3` | Индикаторная панель аккумулятора |
| `battery.display-outline` | `#243746` | Контур индикаторной панели |
| `battery.symbol` | `#283d53` | Символ молнии |
| `flows.house` | `#ffb400` | Поток энергии от инвертора к дому |
| `flows.grid` | `#087bff` | Поток энергии от сети к инвертору |
| `flows.solar_1` | `#087bff` | Поток от первого массива к инвертору |
| `flows.solar_2` | `#087bff` | Поток от второго массива к инвертору |
| `flows.battery_red` | `#f02b20` | Красная линия потока к аккумулятору |
| `flows.battery_green` | `#13b944` | Зелёная линия потока к аккумулятору |

Ключи первого и второго массивов намеренно независимы, даже если их начальные значения совпадают. Цветовые ссылки SVG разрешаются SceneComposer; локальные цвета в SVG запрещены.


## Пользовательские объекты

Эти ключи задают цвета для создаваемых в редакторе текстовых блоков, кнопок, информационных панелей и измерительных индикаторов. В каждой схеме отдельно задаются фон, контур, основной текст и акцент.

| Ключ | Значение | Назначение и потребители |
|---|---|---|
| `user_objects.handle` | `#f2b632` | Маркер изменения размера выбранного пользовательского объекта |
| `user_objects.blue.background` | `#dceeff` | Фон синей схемы |
| `user_objects.blue.outline` | `#225b91` | Контур синей схемы |
| `user_objects.blue.text` | `#12304a` | Текст синей схемы |
| `user_objects.blue.accent` | `#087bff` | Акцент синей схемы |
| `user_objects.green.background` | `#e0f3df` | Фон зелёной схемы |
| `user_objects.green.outline` | `#387a3c` | Контур зелёной схемы |
| `user_objects.green.text` | `#1d3d22` | Текст зелёной схемы |
| `user_objects.green.accent` | `#13b944` | Акцент зелёной схемы |
| `user_objects.orange.background` | `#fff0d6` | Фон оранжевой схемы |
| `user_objects.orange.outline` | `#a45b13` | Контур оранжевой схемы |
| `user_objects.orange.text` | `#51310d` | Текст оранжевой схемы |
| `user_objects.orange.accent` | `#ff9f1c` | Акцент оранжевой схемы |
| `user_objects.red.background` | `#ffe1df` | Фон красной схемы |
| `user_objects.red.outline` | `#9e3029` | Контур красной схемы |
| `user_objects.red.text` | `#4a1815` | Текст красной схемы |
| `user_objects.red.accent` | `#e34b43` | Акцент красной схемы |
| `user_objects.light.background` | `#f4f6f8` | Фон светлой схемы |
| `user_objects.light.outline` | `#586574` | Контур светлой схемы |
| `user_objects.light.text` | `#263746` | Текст светлой схемы |
| `user_objects.light.accent` | `#8398aa` | Акцент светлой схемы |

