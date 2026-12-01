# Egorika Vehicle Studio — local development build

Local release candidate 0.4.1, based on the published 0.3.10. The former 0.3.11 development version has been renamed. This build has not been published to GitHub.

Extract the complete ZIP and run **EgorikaVehicleStudio.exe**. Windows x64 and .NET Framework 4.8 or 4.8.1 are required. Runtime libraries, fonts, icons, stock thumbnails and a shared vehicle texture library are included. The included runtime needs no first-launch download.

## Recent changes

- Project saves retry temporary Windows file-lock errors during atomic replacement, keeping the previous project in `.bak`. If replacement remains blocked, a complete `.recovery.egvehicle` copy is retained and its path is shown; diagnostic details are written to `logs/project-save-*.txt`. Retries run in the background and are limited to three seconds.
- Wheel packs autosave independently of vehicles to `settings/wheel-session.xml`, with an atomic write and a `.bak` recovery copy. Category assignments, order, labels, custom links and source references are restored after restart. Keep the original wheel folders/RPF files available for model previews.
- Imported replacements take priority over same-named base wheels. Their thumbnails use a project-specific namespace under `settings/wheel-thumbs`; stock thumbnails stay unchanged. The namespace is also saved in `.egvehicle` projects.
- Exported wheel metadata includes category-index/name comments while retaining the positional `Wheels/Item` structure.
- Viewport guides appear on startup and after New Project. The unlit floor grid is visible from both sides.
- Dragged parts now use a single borderless label; wheel cards use their image and caption. The visual follows the pointer with a transparent, non-activating window so it does not intercept drop targets.
- Lighting editors, corona overlays, vehicle lamp emission and their import/export tools are excluded from the 0.4.1 code and executable. The separate `EgorikaVehicleStudio-0.4.2` project retains experimental lighting. Original light metadata and legacy project preferences pass through without activating any preview; old lighting areas migrate to Carvariations editors.
- **Viewport overlays → Character / seating** loads the multiplayer male `mp_m_freemode_01` or female `mp_f_freemode_01`, with fixed clothing and native game size. Several seats can be occupied simultaneously. The vehicle's `vehicles.meta` layout resolves the selected seat and its native `sit` animation through `vehiclelayouts.meta` and the game's clip sets. There are no height or position adjustments; legacy project offsets are ignored. The first load needs a configured GTA V installation; resolved character assets and the pose definition are cached and included in saved projects for offline reopening. Opaque clothing now ignores shader-data alpha. Driver arms use stationary two-bone IK toward the actual steering wheel. This is a static fit preview; game collision and the complete dynamic animation/IK system are not simulated. Character assets are excluded from vehicle-pack export and from the application's distribution.
- German and Ukrainian are included, bringing the interface to seven languages. Translation data is embedded in the EXE and needs no network connection.

- Wheel preview uses Direct3D 11 with cached geometry and textures, normal maps and specular maps. WARP/software fallback is available. Normal and custom slots are independent. The custom image has an unlink button; an empty slot shows **+ Add custom tyre**.
- Dragged cards/parts show a moving copy and caption. The original is dimmed; drop feedback shows insertion order or the receiving link.
- Carcols hover preparation waits 130 ms, caches prepared parts and clears the contour immediately on leave. Switching workspaces preserves the tuning list position.
- **Edit** provides Undo, Redo and a 20-action history for the current session. Typed edits in the same field are grouped. History resets when another project/model is opened; it does not undo external file writes.
- **Livery Template** uses shader and texture-slot hints to select livery UVs automatically, with manual UV1/UV2 and material selection plus PNG/SVG export.
- Plate probabilities and exposed-edge windows use editable blocks in Carvariations. The plate block opens the existing plate preview.
- The Modules menu has been removed; editors remain available through workspaces and the area selector.

## Vehicle packs

Click the source/pack selector above the object LOD controls. For a standalone vehicle it opens the vehicle-pack manager. For a source containing several vehicles, its selection menu includes **Create/edit vehicle pack**.

Add the current car, YFT files or `.egvehicle` projects. Double-click a vehicle to reopen its individual saved project. Removing a vehicle from the pack leaves its source files untouched. The pack session and per-car snapshots are saved in `settings/vehicle-pack`.

Export creates either a new FiveM resource folder with `fxmanifest.lua`, `stream` and `data`, or a DLC `dlc.rpf` containing vehicle resources and registration files. Metadata is merged by kind: vehicles, carcols, carvariations, handling and vehicle layouts. Identical shared definitions are deduplicated; conflicting definitions, modkit IDs and different assets sharing a filename stop export. Source `vehicles.meta` is required for each car; attach it in the manager if it was unavailable at import. Source handling and layouts can also be attached. Stock handling/layout references can continue to use the installed game's definitions.

The exported resources have been reopened and validated with the reader. Actual installation and behavior inside GTA V/FiveM have not been tested in this local pass.

## Textures and saved projects

`assets/shared` contains shared vehicle dictionaries. Interior dictionaries are loaded only when a referenced texture needs them. Local model dictionaries take priority. Saving a model while its game/archive source is available captures resolved vehicle texture dependencies into its project. Pack export carries the saved vehicle assets and uses a self-contained vehicle dictionary where available.

A missing mod texture cannot be recovered from the shared library: provide the mod's own YTD/source once before saving. Runtime-generated game textures are outside this library. Game texture data retains its original ownership; the program's source license applies to the program code.

## Русский

Распакуйте ZIP целиком и запустите **EgorikaVehicleStudio.exe**. Нужны Windows x64 и .NET Framework 4.8/4.8.1. Библиотеки, шрифт, иконки, картинки стандартных автомобилей и общие автомобильные текстуры включены; загрузка библиотек при первом запуске не требуется.

Менеджер пака открывается через название источника над LOD. Можно добавлять автомобили, удалять их из пака, открывать отдельные проекты и экспортировать новый ресурс FiveM либо DLC RPF. Каждый автомобиль сохраняет собственные meta; при экспорте они объединяются по типам. При конфликте экспорт останавливается с описанием. Если исходного vehicles.meta не было, его нужно добавить в менеджере. Работа экспорта проверена повторным чтением файлов; в самой игре этот прогон не проводился.

Общие текстуры находятся в `assets/shared`. Собственные текстуры автомобиля сохраняются в проект и экспортируемый пак, когда доступен их исходный архив/папка. Отсутствующую текстуру мода нужно предоставить до сохранения. Релизная версия переименована из 0.3.11 в 0.4.1. Код редактора и предпросмотра света удалён из неё и сохранён в отдельном проекте 0.4.2; исходные данные света в meta сохраняются.

Настройки, пресеты, восстановление сессии и черновики хранятся в `settings`. Не удаляйте эту папку при обновлении. Старые проекты читаются новой версией.

В наложениях 3D-вида можно включить мужчину или женщину из мультиплеера, `mp_m_freemode_01` / `mp_f_freemode_01`, для проверки посадки. Размер игровой, без регулировок роста и смещения; старые ручные смещения игнорируются. Поза выбирается по `layout` из `vehicles.meta`, данным сиденья в `vehiclelayouts.meta` и игровой анимации `sit`. Для первой загрузки нужен путь к установленной GTA V; затем ресурсы сохраняются в кэше и проекте. Можно выбрать несколько сидений. Прозрачность одежды исправлена; руки водителя подгоняются к рулю статической двухкостной IK. Полная игровая IK, динамическая анимация и столкновения не эмулируются. Персонаж не добавляется в экспорт автомобиля и не включён в архив самой программы.
