# Изображения городов настольной сцены

18 отдельных PNG в `Assets/Resurses/CitySprites/` созданы встроенным инструментом image_gen. Фон прозрачный, надписей и табличек внутри изображений нет. Названия отображают существующие CityNode / TextMeshPro над городами; TabletopCityLabel привязывает подписи к верхней границе изображения при повороте камеры.

Палитра соответствует `MapCartographyGraphic.ProvinceColor` и легенде миникарты: столица — фиолетовый `#A659D9`, пустыня — охристый `#E6A126`, горы — красный `#BF3342`, побережье — бирюзовый `#1AB8CC`, речная провинция — зелёный `#29A647`. Это художественные акценты крыш, навесов и флагов, а не перекрашивание всей архитектуры одним цветом.

Точные запросы генерации, названия городов и соответствие файлов находятся в [GenerationPrompts.json](../Resurses/CitySprites/GenerationPrompts.json).
Запросы дополнительной очистки фона трёх изображений сохранены в [BackgroundCleanupPrompts.json](../Resurses/CitySprites/BackgroundCleanupPrompts.json).

`TabletopCitySpriteSetup` выбирает изображение по числовому префиксу исходного CityData-ассета (1–18), независимо от порядка городов в списке CityManager. `TabletopGameplaySetup.ConfigureCityLabels` подключает спрайты как при обновлении оформления, так и при пересоздании настольного макета. Ширина фигурки сохраняется; пропорции PNG не искажаются. Импорт: Sprite / Single, 100 PPU, pivot `(0.5, 0.08)`, alpha transparency, mipmaps, Clamp, без сжатия, максимальный размер 2048.

Обновление существующей сцены: **Tools → Камера → Обновить спрайты городов** вне Play Mode, после сохранения текущих изменений сцены. Команда сохраняет `TabletopCameraStudy.unity`.

Проверка, когда проект закрыт в другом Editor: Unity `-batchmode -projectPath <project> -executeMethod TabletopCitySpriteSetup.ApplyAndPreviewBatch -quit -logFile <log>`. Маркер успеха — `TABLETOP_CITY_SPRITE_CHECKS_PASSED`. Проверяются соответствия 18 изображений городам, наличие alpha и существующие связи игровой сцены; общий план и приближение сохраняются в `Library/CameraStudyPreview/CitySpritesBoard.png` и `CitySpritesClose.png`. Это редакторская проверка оформления, без Play Mode и без player build.

Проверка 2026-11-04: все 18 PNG прочитаны, проверены прозрачные и непрозрачные участки alpha и соответствие GUID городам в сериализованной сцене. Изменены только 18 ссылок SpriteRenderer и 18 пропорциональных масштабов изображений; прочие блоки сцены совпадают с исходными. Обзор набора с корректным alpha-композитингом: `Library/CameraStudyPreview/CitySpritesOverview.png`. Запуск Unity остановился до импорта и компиляции из-за отсутствия действующей лицензии Editor (`No valid Unity Editor license found`, `Library/CitySpritesCheck.log`); рендер сцены и проверки Editor пока не выполнены.
