# WORKSPACE_THEME — палитра рабочей среды

Единственный источник цветовых значений рабочей области, в которой пользователь выполняет задачи и запускает алгоритмы: фон, панели, блоки, контейнеры, рабочие элементы управления, графики, результаты, статусы, индикаторы, предупреждения и выделение объектов.

Файл палитры: [colors.json](colors.json).

## Правила добавления переменных

Каждая запись в объекте colors должна иметь стабильное понятное имя. Имена группируются по компоненту и назначению. Фактические значения задаются только в colors.json.

## Реестр цветовых переменных

| Переменная | Значение | Участок интерфейса | Состояние |
|---|---|---|---|
| list.background | #FFFFFF | Правая область содержимого проекта | Обычное |
| list.overlay.background | #00FFFFFF | Фон списка файлов поверх фоновой схемы; полностью прозрачная заливка | Обычное |
| text.primary | #000000 | Текст элементов правой области | Обычное |

Никакие цвета рабочей среды не определяются в коде компонентов или ресурсах. Автоматическая проверка контролирует это ограничение.


## Цвета графиков мониторинга дома

| Переменная | Значение | Назначение |
|---|---|---|
| chart.series.voltage | DodgerBlue | Ряд напряжения |
| chart.series.power | OrangeRed | Ряд мощности |
| chart.series.energy | ForestGreen | Ряд энергии |
| chart.grid | LightGray | Сетка графика |
| chart.axis | DimGray | Подписи и оси графика |

## Цвета графической сцены рабочего пространства

### Фон, солнце и ландшафт

| Переменная | Значение | Назначение |
|---|---|---|
| `scene.sky.gradient.top` | `#ff38bdf8` | Небо: верх градиента |
| `scene.sky.gradient.middle` | `#ff7dd3fc` | Небо: середина градиента |
| `scene.sky.gradient.bottom` | `#ffbae6fd` | Небо: низ градиента |
| `scene.sun.fill` | `#fffde047` | Солнце: заливка диска |
| `scene.sun.ray.fill` | `#ff000000` | Солнце: заливка лучей (служебное свойство Line) |
| `scene.sun.ray.stroke` | `#fffde047` | Солнце: цвет лучей |
| `scene.landscape.far.fill` | `#ff22c55e` | Ландшафт: дальний план |
| `scene.landscape.middle.fill` | `#ff16a34a` | Ландшафт: средний план |
| `scene.landscape.front.fill` | `#ff15803d` | Ландшафт: передний план |
| `scene.title.text` | `#ffe2e8f0` | Заголовок схемы |

### Деревья

| Переменная | Значение | Назначение |
|---|---|---|
| `trees.trunk.fill` | `#ff7c3f00` | Деревья: ствол |
| `trees.trunk.stroke` | `#ff5a2d00` | Деревья: контур ствола |
| `trees.shadow.fill` | `#3f000000` | Деревья: тень |
| `trees.foliage.dark` | `#ff15803d` | Деревья: тёмная листва |
| `trees.foliage.middle` | `#ff16a34a` | Деревья: основная листва |
| `trees.foliage.base` | `#ff22c55e` | Деревья: светлая листва |
| `trees.foliage.highlight` | `#ff4ade80` | Деревья: блики листвы |

### Подпись и индикатор дома

| Переменная | Значение | Назначение |
|---|---|---|
| `house.label.text` | `#ffe2e8f0` | Подпись дома |
| `house.status.indicator` | `#ff22c55e` | Индикатор дома |

### Дом

| Переменная | Значение | Назначение |
|---|---|---|
| `house.wall.fill` | `#fff3eee3` | Дом: стены |
| `house.wall.stroke` | `#ff44586a` | Дом: контур стен |
| `house.roof.fill` | `#ffbd4c24` | Дом: крыша |
| `house.roof.stroke` | `#ff71321d` | Дом: контур крыши |
| `house.roof.highlight` | `#ffe77836` | Дом: светлый акцент крыши |
| `house.leftWindow.fill` | `#ffffdc8c` | Дом: левое окно |
| `house.leftWindow.stroke` | `#ff654a2b` | Дом: рамка левого окна |
| `house.window.detail.fill` | `#ff000000` | Дом: заливка деталей окон |
| `house.leftWindow.detail.stroke` | `#ff654a2b` | Дом: детали левого окна |
| `house.door.fill` | `#ffa85b2a` | Дом: дверь |
| `house.door.stroke` | `#ff57351f` | Дом: контур двери |
| `house.door.handle` | `#ffffe28a` | Дом: дверная ручка |
| `house.rightWindow.fill` | `#ffaee3ff` | Дом: правое окно |
| `house.rightWindow.stroke` | `#ff604d39` | Дом: рамка правого окна |
| `house.rightWindow.detail.stroke` | `#ffffffff` | Дом: детали правого окна |
| `house.sideWindow.fill` | `#ffe8e4da` | Дом: боковое окно |
| `house.sideWindow.stroke` | `#ff64717b` | Дом: контур бокового окна |

### Солнечные панели

| Переменная | Значение | Назначение |
|---|---|---|
| `solarPanels.frame.stroke` | `#ff1e3a8a` | Солнечные панели: рамка |
| `solarPanels.surface.gradient.top` | `#ff1e40af` | Солнечные панели: верх градиента |
| `solarPanels.surface.gradient.bottom` | `#ff1e3a8a` | Солнечные панели: низ градиента |
| `solarPanels.cells.stroke` | `#3fffffff` | Солнечные панели: границы ячеек |
| `solarPanels.mount.fill` | `#ff475569` | Солнечные панели: опоры |
| `solarPanels.label.text` | `#ffe2e8f0` | Солнечные панели: подписи |
| `solarPanels.power.text` | `#fffacc15` | Солнечные панели: мощность |

### Инвертор

| Переменная | Значение | Назначение |
|---|---|---|
| `inverter.body.stroke` | `#ff0f172a` | Инвертор: контур корпуса |
| `inverter.body.gradient.top` | `#ff334155` | Инвертор: верх корпуса |
| `inverter.body.gradient.bottom` | `#ff1e293b` | Инвертор: низ корпуса |
| `inverter.text.primary` | `#ffe2e8f0` | Инвертор: основной текст |
| `inverter.display.shadow` | `#66000000` | Инвертор: тень дисплея |
| `inverter.display.stroke` | `#ff38bdf8` | Инвертор: контур дисплея |
| `inverter.display.gradient.top` | `#ff0ea5e9` | Инвертор: верх дисплея |
| `inverter.display.gradient.bottom` | `#ff0369a1` | Инвертор: низ дисплея |
| `inverter.display.text` | `#ffffffff` | Инвертор: текст дисплея |
| `inverter.status.warning` | `#fffacc15` | Инвертор: предупреждение |
| `inverter.status.ok` | `#ff22c55e` | Инвертор: статус нормы |
| `inverter.button.fill` | `#ff475569` | Инвертор: кнопки |
| `inverter.button.stroke` | `#ff94a3b8` | Инвертор: контур кнопок |
| `inverter.button.caption` | `#ff94a3b8` | Инвертор: подпись управления |

### Электросеть

| Переменная | Значение | Назначение |
|---|---|---|
| `grid.tower.fill` | `#ff64748b` | Сеть: опора ЛЭП |
| `grid.wire.fill` | `#ff000000` | Сеть: заливка линий (служебное свойство Line) |
| `grid.wire.stroke` | `#ff94a3b8` | Сеть: провода |
| `grid.insulator.fill` | `#fffacc15` | Сеть: изоляторы |
| `grid.label.text` | `#ffe2e8f0` | Сеть: подпись |
| `grid.power.text` | `#fffacc15` | Сеть: мощность |

### Аккумулятор

| Переменная | Значение | Назначение |
|---|---|---|
| `battery.frame.stroke` | `#ff475569` | Аккумулятор: внешний контур |
| `battery.title.text` | `#ffe2e8f0` | Аккумулятор: заголовок |
| `battery.cell.stroke` | `#ff0a1628` | Аккумулятор: контур ячеек |
| `battery.cell.gradient.top` | `#ff475569` | Аккумулятор: верх градиента ячеек |
| `battery.cell.gradient.bottom` | `#ff1e293b` | Аккумулятор: низ градиента ячеек |
| `battery.cell.number.text` | `#ff38bdf8` | Аккумулятор: номера ячеек |
| `battery.cell.voltage.text` | `#ff22c55e` | Аккумулятор: напряжение ячеек |
| `battery.cell.soc.text` | `#fff472b6` | Аккумулятор: уровень заряда ячеек |
| `battery.soc.track` | `#ff1e293b` | Аккумулятор: фон индикатора заряда |
| `battery.soc.fill` | `#ff22c55e` | Аккумулятор: заполнение индикатора заряда |
| `battery.footer.text` | `#fffacc15` | Аккумулятор: нижняя строка состояния |