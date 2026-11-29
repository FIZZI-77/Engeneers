[![Космическая промышленная станция из обновления Heavy Industry](https://www.spaceengineersgame.com/wp-content/uploads/2021/07/HeavyIndustry_NoTitles_resized.png)](https://www.spaceengineersgame.com/update-1-199-heavy-industry/)

# Engeneers

**Автоматика для станций и баз в Space Engineers.** Скрипты написаны на C# и запускаются внутри игры через `Programmable Block`.

## Четырёхэтажный лифт

Две цепочки по пять поршней поднимают одну платформу. Лифт обслуживает этажи `-2`, `-1`, `1` и `2` и принимает команды с площадок и из кабины. Скрипт выполняет вызовы по очереди, согласует движение обеих сторон и останавливает платформу при сбое. Высоты этажей задаются в `Custom Data`.

| Документация | Что внутри |
| --- | --- |
| [Установка и первый запуск](Elevator/README.md#настройка-в-игре) | Схема сборки, группы поршней, калибровка этажей и привязка восьми кнопок. |
| [Диагностика](Elevator/README.md#диагностика) | Команды терминала, примеры вывода и разбор сбоев. |
| [Исходный код](Elevator/Elevator.cs) | Скрипт, который можно сразу вставить в редактор `Programmable Block`. |

## Центр мониторинга базы

ЖК-панели показывают запасы всей базы, заряд батарей и выработку, снаряды по орудиям и предупреждения о низких запасах. [Настройка панелей и порогов](Monitoring/README.md) · [Как работает скрипт](Monitoring/README.md#как-работает-скрипт) · [Скрипт для Programmable Block](Monitoring/monitoring.cs).

## Индикация стыковочных портов

Пары ламп показывают состояние четырёх стыковочных портов. Зелёный означает, что порт свободен, жёлтый — что можно пристыковаться, красный — что корабль пристыкован. [Настройка портов](SpaceGates/README.md) · [Диагностика](SpaceGates/README.md#диагностика) · [Скрипт для Programmable Block](SpaceGates/gate.cs).

---

<details>
<summary>Программируемый блок из обновления Automatons (GIF)</summary>

![Анимация программируемого блока Automatons](https://www.spaceengineersgame.com/wp-content/uploads/2022/11/Automaton-Programmable-Block.gif)

</details>

Материалы Keen Software House. [Обложка Heavy Industry](https://www.spaceengineersgame.com/update-1-199-heavy-industry/) · [Анимация Automatons](https://www.spaceengineersgame.com/update-1-202-automatons/) · [Станция Pertam Orbiter (GIF, 33 МБ)](https://www.spaceengineersgame.com/wp-content/uploads/2021/07/Pertam-Orbiter.gif)
