using System;
using System.Collections.Generic;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;

namespace SentinelViewer
{
    sealed class MetadataTooltipConverter : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, CultureInfo culture) { return new TextBlock { Text = value as string ?? "", TextWrapping = TextWrapping.Wrap, MaxWidth = 430 }; }
        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) { throw new NotSupportedException(); }
    }
    static class MetadataHelp
    {
        internal static string Light(string path)
        {
            var parts = path.Split('/'); string section = parts[0], key = parts.Length > 1 ? parts[1] : parts[0]; bool corona = section.IndexOf("Corona", StringComparison.OrdinalIgnoreCase) >= 0;
            string group = section == "headLight" ? Ui.Text("Передние фары", "Headlights") : section == "tailLight" ? Ui.Text("Задние габариты и стоп-сигналы", "Rear position/brake lamps") : section == "indicator" ? Ui.Text("Поворотники", "Indicators") : section == "reversingLight" ? Ui.Text("Задний ход", "Reverse lamps") : section;
            string description;
            switch (key)
            {
                case "id": return Ui.Text("ID световой настройки (0–255). На него ссылается lightSettings в carvariations. Несколько машин могут использовать один ID; изменение общей настройки затронет их все.", "Light-setting ID (0–255), referenced by carvariations lightSettings. Multiple vehicles can share an ID; editing a shared definition affects all references.");
                case "intensity": description = corona ? Ui.Text("Яркость ближнего игрового ореола. Это отдельный эффект, а не яркость меша лампы.", "Near game-corona intensity. This is a separate effect, not the lamp mesh's brightness.") : Ui.Text("Яркость источника, освещающего окружающие поверхности. Ноль выключает его вклад. Свечение самой лампы задаётся текстурой и emissiveMultiplier материала модели отдельно.", "Intensity of the source illuminating surrounding surfaces. Zero disables its contribution. The lamp mesh emits separately through its texture and material emissiveMultiplier."); break;
                case "falloffMax": description = Ui.Text("Максимальная дальность освещения в игровых единицах (метрах).", "Maximum illumination range in game units (meters)."); break;
                case "falloffExponent": description = Ui.Text("Крутизна затухания света с расстоянием. Большее значение даёт более быстрое падение яркости.", "Distance-falloff exponent. Larger values produce a steeper decrease in brightness."); break;
                case "innerConeAngle": description = Ui.Text("Внутренний угол конуса в градусах: область полной яркости. Не должен превышать outerConeAngle.", "Inner cone angle in degrees: the fully lit region. Must not exceed outerConeAngle."); break;
                case "outerConeAngle": description = Ui.Text("Внешний угол конуса в градусах: граница светового пучка. Не должен быть меньше innerConeAngle.", "Outer cone angle in degrees: the beam boundary. Must not be smaller than innerConeAngle."); break;
                case "color": description = Ui.Text("Цвет света в шестнадцатеричном RGB/ARGB, например 0xFFFFFFFF — белый, 0xFFFF0000 — красный.", "Hexadecimal RGB/ARGB light color: 0xFFFFFFFF is white, 0xFFFF0000 is red."); break;
                case "textureName": description = Ui.Text("Имя игровой текстуры проекции светового пучка. Сохраняется для игры; в текущем просмотрщике такая проекция не воспроизводится.", "Game light-projection texture name. Exported for the game; this viewer does not reproduce the projection texture."); break;
                case "mirrorTexture": description = Ui.Text("Зеркальное отображение текстуры проекции в игре.", "Mirrors the projection texture in the game."); break;
                case "emmissiveBoost": description = Ui.Text("Игровой флаг усиления эмиссии. В XML имя записано именно emmissiveBoost. Отдельный эффект этого флага в просмотрщике не эмулируется.", "Game emission-boost flag, spelled emmissiveBoost in XML. Its separate game effect is not emulated by this viewer."); break;
                case "size": description = Ui.Text("Размер ближнего ореола (короны).", "Near corona size."); break;
                case "size_far": description = Ui.Text("Размер ореола на большом расстоянии.", "Far corona size."); break;
                case "intensity_far": description = Ui.Text("Яркость ореола на большом расстоянии.", "Far corona intensity."); break;
                case "numCoronas": description = Ui.Text("Число ореолов для этого типа лампы.", "Number of coronas for this lamp type."); break;
                case "distBetweenCoronas": case "distBetweenCoronas_far": description = Ui.Text("Расстояние между ореолами; вариант _far применяется вдали.", "Separation between coronas; the _far variant applies at long distances."); break;
                case "xRotation": case "yRotation": case "zRotation": description = Ui.Text("Поворот игрового ореола по указанной оси.", "Game corona rotation around the specified axis."); break;
                case "zBias": description = Ui.Text("Смещение игрового ореола по глубине, чтобы он не скрывался поверхностью фонаря.", "Game corona depth bias used to keep it visible at the lamp surface."); break;
                case "pullCoronaIn": description = Ui.Text("Игровой флаг pullCoronaIn для положения ореола. Сохраняется в XML.", "Game pullCoronaIn flag controlling corona placement. Preserved in XML."); break;
                case "name": description = Ui.Text("Внутреннее имя световой настройки.", "Internal light-setting name."); break;
                default: description = Ui.Text("XML-параметр световой настройки. Исходное имя и данные сохраняются при экспорте.", "Light-setting XML parameter. Its original name and data are preserved on export."); break;
            }
            return group + "\n" + description + (corona ? "\n" + Ui.Text("Экранный ореол с проверкой перекрытия кузовом. «Центры корон» показывает исходные точки и ряды без подгонки к фаре: красные крестики вне меша, пунктир — перекрытый источник. Калибровка расстояния и размера приблизительная.", "Screen-space halo with body occlusion checks. Corona centers shows raw anchors and rows without fitting to the lamp: red crosses outside the mesh, dashed crosses when occluded. Spacing and size calibration are approximate.") : "");
        }

        internal static string Variation(string path)
        {
            if (path.StartsWith("plateProbabilities")) return Ui.Text("Вероятности типов номерных табличек. Name — уникальное имя типа, Value — неотрицательный целый вес. Разные типы могут иметь разные веса; одинаковые Name не дублируются.", "Plate-type probabilities. Name is the unique type name; Value is a non-negative integer weight. Different plate types may have different weights; duplicate names are not allowed.");
            if (path.StartsWith("windowsWithExposedEdges")) return Ui.Text("Список имён окон с открытыми краями. Одинаковое окно указывается один раз.", "Names of windows with exposed edges. Each name is listed once.");
            if (path.StartsWith("kits")) return Ui.Text("Ссылка на kitName в carcols. Несколько разных modkit допустимы; повтор одной и той же ссылки не нужен.", "A carcols kitName reference. Multiple different kits are allowed; duplicate references are unnecessary.");
            if (path.StartsWith("lightSettings")) return Ui.Text("ID настройки Lights в carcols, от 0 до 255.", "Referenced carcols Lights ID, from 0 to 255.");
            if (path.StartsWith("sirenSettings")) return Ui.Text("ID настройки сирены в carcols, от 0 до 255. Ноль обычно означает отсутствие сирены.", "Referenced carcols siren ID, from 0 to 255. Zero normally means no siren.");
            return path;
        }
    }
}
