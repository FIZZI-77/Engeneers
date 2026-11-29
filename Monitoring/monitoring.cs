// Вставьте весь файл в редактор Programmable Block.
// Метки LCD: [MON], [MON RES], [MON POWER], [MON AMMO], [MON ALERT].

const string SettingsSection = "Monitoring";
const string StockSection = "StockLimits";
const string Uranium = "Ingot/Uranium";
const string Ice = "Ore/Ice";
const string Shells = "AmmoMagazine/LargeCalibreAmmo";
const string BuilderPrefix = "MyObjectBuilder_";
const double PageSeconds = 6;
const double PowerEpsilon = 0.001;

enum Display { Summary, Resources, Power, Ammunition, Alerts }

struct Reserve
{
    public double Stored;
    public double Capacity;
    public double Percent { get { return Capacity > 0 ? 100 * Stored / Capacity : 0; } }

    public void Add(double stored, double capacity)
    {
        Stored += stored;
        Capacity += capacity;
    }
}

struct Artillery
{
    public string Name;
    public double Shells;
}

readonly string[] _tags = { "[MON]", "[MON RES]", "[MON POWER]", "[MON AMMO]", "[MON ALERT]" };
readonly string[] _titles = { "СВОДКА БАЗЫ", "РЕСУРСЫ БАЗЫ", "ЭЛЕКТРОПИТАНИЕ", "АРТИЛЛЕРИЯ", "ПРЕДУПРЕЖДЕНИЯ" };
readonly List<IMyTerminalBlock> _blocks = new List<IMyTerminalBlock>();
readonly List<IMyTextPanel> _panels = new List<IMyTextPanel>();
readonly List<MyInventoryItem> _items = new List<MyInventoryItem>();
readonly List<MyItemType> _acceptedItems = new List<MyItemType>();
readonly List<Artillery> _artillery = new List<Artillery>();
readonly List<string> _stockKeys = new List<string>();
readonly Dictionary<string, double> _stock = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
readonly Dictionary<string, double> _stockLimits = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
readonly List<string> _configurationAlerts = new List<string>();
readonly List<string> _alerts = new List<string>();
readonly List<string>[] _lines = {
    new List<string>(), new List<string>(), new List<string>(), new List<string>(), new List<string>()
};
readonly StringBuilder _screen = new StringBuilder();
readonly StringBuilder _measure = new StringBuilder();
readonly MyIni _ini = new MyIni();

string _customData;
Reserve _battery, _hydrogen, _oxygen;
double _generation, _generationMax, _batteryInput, _batteryOutput;
double _batteryMin, _hydrogenMin, _oxygenMin, _shellsMin, _gunMin;
double _elapsed;
int _nextBlock, _inventoryCount, _baseBlockCount;
bool _scanning;

public Program()
{
    if (string.IsNullOrWhiteSpace(Me.CustomData))
        Me.CustomData =
            "[Monitoring]\nBatteryMinPercent=20\nHydrogenMinPercent=20\nOxygenMinPercent=20\n" +
            "ArtilleryMinTotal=20\nArtilleryMinPerGun=2\n\n[StockLimits]\nIngot.Uranium=10\nOre.Ice=100\n";

    Runtime.UpdateFrequency = UpdateFrequency.Update100 | UpdateFrequency.Once;
}

public void Main(string argument, UpdateType updateSource)
{
    _elapsed += Runtime.TimeSinceLastRun.TotalSeconds;
    string command = (argument ?? "").Trim();
    bool refresh = string.Equals(command, "refresh", StringComparison.OrdinalIgnoreCase);
    if (command.Length > 0 && !refresh)
        Echo("Команда для немедленного обновления: refresh");

    if (!_scanning || refresh)
        BeginScan();

    while (_nextBlock < _blocks.Count)
    {
        var block = _blocks[_nextBlock++];
        if (!block.Closed && block.IsSameConstructAs(Me))
            ReadBlock(block);

        // На больших станциях продолжаем со следующего блока на очередном тике.
        if (Runtime.CurrentInstructionCount >= Runtime.MaxInstructionCount / 2 && _nextBlock < _blocks.Count)
        {
            Runtime.UpdateFrequency = UpdateFrequency.Update100 | UpdateFrequency.Once;
            return;
        }
    }

    // Оставляем отрисовке отдельный тик, если большая часть лимита уже израсходована.
    if (Runtime.CurrentInstructionCount >= Runtime.MaxInstructionCount / 2)
    {
        Runtime.UpdateFrequency = UpdateFrequency.Update100 | UpdateFrequency.Once;
        return;
    }

    _scanning = false;
    BuildDisplays();
    Publish();
    Runtime.UpdateFrequency = UpdateFrequency.Update100;
}

void BeginScan()
{
    if (_customData != Me.CustomData)
    {
        _customData = Me.CustomData;
        ReadSettings();
    }

    _stock.Clear();
    _artillery.Clear();
    _panels.Clear();
    _battery = _hydrogen = _oxygen = new Reserve();
    _generation = _generationMax = _batteryInput = _batteryOutput = 0;
    _inventoryCount = _baseBlockCount = _nextBlock = 0;
    _blocks.Clear();
    GridTerminalSystem.GetBlocks(_blocks);
    _scanning = true;
}

void ReadSettings()
{
    _configurationAlerts.Clear();
    _stockLimits.Clear();
    _stockLimits[Uranium] = 10;
    _stockLimits[Ice] = 100;
    MyIniParseResult result;
    if (!_ini.TryParse(_customData, out result))
    {
        _configurationAlerts.Add("ОШИБКА CUSTOM DATA | " + result);
        _ini.Clear();
    }

    _batteryMin = ReadLimit(SettingsSection, "BatteryMinPercent", 20, 100);
    _hydrogenMin = ReadLimit(SettingsSection, "HydrogenMinPercent", 20, 100);
    _oxygenMin = ReadLimit(SettingsSection, "OxygenMinPercent", 20, 100);
    _shellsMin = ReadLimit(SettingsSection, "ArtilleryMinTotal", 20);
    _gunMin = ReadLimit(SettingsSection, "ArtilleryMinPerGun", 2);

    var keys = new List<MyIniKey>();
    _ini.GetKeys(StockSection, keys);
    foreach (var key in keys)
    {
        string name = key.Name;
        int separator = name.IndexOf('.');
        if (separator <= 0 || separator == name.Length - 1)
        {
            _configurationAlerts.Add("НЕВЕРНЫЙ КЛЮЧ | " + name);
            continue;
        }

        string id = name.Substring(0, separator) + "/" + name.Substring(separator + 1);
        double fallback;
        _stockLimits.TryGetValue(id, out fallback);
        _stockLimits[id] = ReadLimit(StockSection, name, fallback);
    }
}

double ReadLimit(string section, string key, double fallback, double max = double.MaxValue)
{
    var setting = _ini.Get(section, key);
    if (setting.IsEmpty)
        return fallback;

    double value = setting.ToDouble(double.NaN);
    if (!double.IsNaN(value) && value >= 0 && value <= max)
        return value;

    _configurationAlerts.Add("НЕВЕРНЫЙ ПОРОГ | " + key);
    return fallback;
}

void ReadBlock(IMyTerminalBlock block)
{
    _baseBlockCount++;
    var panel = block as IMyTextPanel;
    if (panel != null && FindView(panel.CustomName) >= 0)
        _panels.Add(panel);

    var battery = block as IMyBatteryBlock;
    var producer = block as IMyPowerProducer;
    if (battery != null)
    {
        _battery.Add(battery.CurrentStoredPower, battery.MaxStoredPower);
        _batteryInput += battery.CurrentInput;
        _batteryOutput += battery.CurrentOutput;
    }
    else if (producer != null && producer.IsWorking)
    {
        _generation += producer.CurrentOutput;
        _generationMax += producer.MaxOutput;
    }

    var tank = block as IMyGasTank;
    if (tank != null)
        ReadTank(tank);

    bool gun = block is IMyUserControllableGun;
    bool artillery = false;
    double shells = 0;
    int count = block.InventoryCount;
    for (int i = 0; i < count; i++)
    {
        var inventory = block.GetInventory(i);
        if (inventory == null)
            continue;

        _inventoryCount++;
        if (gun && !artillery)
            artillery = UsesArtilleryShells(block, inventory);

        _items.Clear();
        inventory.GetItems(_items);
        foreach (var item in _items)
        {
            string id = ItemId(item.Type);
            double amount = (double)item.Amount;
            double total;
            _stock.TryGetValue(id, out total);
            _stock[id] = total + amount;
            if (gun && id == Shells)
                shells += amount;
        }
    }

    if (artillery || shells > 0)
        _artillery.Add(new Artillery { Name = SingleLine(block.CustomName), Shells = shells });
}

bool UsesArtilleryShells(IMyTerminalBlock block, IMyInventory inventory)
{
    string subtype = block.BlockDefinition.SubtypeName ?? "";
    if (subtype.IndexOf("LargeCalibre", StringComparison.OrdinalIgnoreCase) >= 0 ||
        subtype.IndexOf("Artillery", StringComparison.OrdinalIgnoreCase) >= 0)
        return true;

    _acceptedItems.Clear();
    inventory.GetAcceptedItems(_acceptedItems);
    bool acceptsShells = false;
    foreach (var type in _acceptedItems)
    {
        if (type.TypeId != BuilderPrefix + "AmmoMagazine")
            return false;
        if (type.SubtypeId == "LargeCalibreAmmo")
            acceptsShells = true;
    }
    return acceptsShells;
}

void ReadTank(IMyGasTank tank)
{
    string subtype = tank.BlockDefinition.SubtypeName ?? "";
    bool hydrogen = subtype.IndexOf("Hydrogen", StringComparison.OrdinalIgnoreCase) >= 0;
    bool oxygen = subtype.IndexOf("Oxygen", StringComparison.OrdinalIgnoreCase) >= 0;
    if (!hydrogen && !oxygen)
    {
        var inventory = tank.InventoryCount > 0 ? tank.GetInventory(0) : null;
        if (inventory != null)
        {
            _acceptedItems.Clear();
            inventory.GetAcceptedItems(_acceptedItems);
            foreach (var type in _acceptedItems)
            {
                hydrogen |= type.SubtypeId == "HydrogenBottle";
                oxygen |= type.SubtypeId == "OxygenBottle";
            }
        }

        // Основной кислородный бак в игре может иметь пустой подтип.
        if (!hydrogen && !oxygen && subtype.Length == 0)
            oxygen = tank.BlockDefinition.TypeIdString == BuilderPrefix + "OxygenTank";
    }

    if (hydrogen && !oxygen)
        _hydrogen.Add(tank.Capacity * tank.FilledRatio, tank.Capacity);
    if (oxygen && !hydrogen)
        _oxygen.Add(tank.Capacity * tank.FilledRatio, tank.Capacity);
}

void BuildDisplays()
{
    foreach (var lines in _lines)
        lines.Clear();
    _alerts.Clear();
    _alerts.AddRange(_configurationAlerts);
    if (_battery.Capacity > 0 && _battery.Percent < _batteryMin)
        _alerts.Add("МАЛО ЭНЕРГИИ | заряд " + Percent(_battery.Percent));
    if (_generation < PowerEpsilon && _batteryOutput - _batteryInput >= PowerEpsilon)
        _alerts.Add("НЕТ ВЫРАБОТКИ | батареи разряжаются");
    if (_hydrogen.Capacity > 0 && _hydrogen.Percent < _hydrogenMin)
        _alerts.Add("МАЛО ВОДОРОДА | " + Percent(_hydrogen.Percent));
    if (_oxygen.Capacity > 0 && _oxygen.Percent < _oxygenMin)
        _alerts.Add("МАЛО КИСЛОРОДА | " + Percent(_oxygen.Percent));

    _stockKeys.Clear();
    _stockKeys.AddRange(_stockLimits.Keys);
    _stockKeys.Sort(StringComparer.Ordinal);
    foreach (string id in _stockKeys)
    {
        double amount = Amount(id);
        if (amount >= _stockLimits[id])
            continue;

        string warning = id == Uranium ? "МАЛО УРАНА" : id == Ice ? "МАЛО ЛЬДА" : "МАЛО | " + StockName(id);
        _alerts.Add(warning + " | " + Quantity(id, amount));
    }

    double shellTotal = Amount(Shells);
    double inGuns = 0;
    foreach (var gun in _artillery)
        inGuns += gun.Shells;
    double outsideGuns = Math.Max(0, shellTotal - inGuns);
    var ammunition = _lines[(int)Display.Ammunition];
    ammunition.Add("Всего снарядов: " + Number(shellTotal));
    ammunition.Add("Вне артиллерии: " + Number(outsideGuns));
    ammunition.Add("В артиллерии: " + Number(inGuns));
    if (_artillery.Count == 0)
        ammunition.Add("Артиллерия не найдена");
    else if (shellTotal < _shellsMin)
        _alerts.Add("МАЛО АРТСНАРЯДОВ | всего " + Number(shellTotal));

    _artillery.Sort((a, b) => StringComparer.Ordinal.Compare(a.Name, b.Name));
    foreach (var gun in _artillery)
    {
        string row = Number(gun.Shells) + " шт. | " + gun.Name;
        if (gun.Shells < _gunMin)
        {
            _alerts.Add("МАЛО СНАРЯДОВ | " + row);
            row = "! " + row;
        }
        ammunition.Add(row);
    }

    var power = _lines[(int)Display.Power];
    power.Add("Генерация: " + Number(_generation) + " МВт");
    power.Add("Мощность источников: " + Number(_generationMax) + " МВт");
    power.Add("Батареи: " + ReserveText(_battery, "МВт·ч"));
    power.Add("На заряд: " + Number(_batteryInput) + " МВт");
    power.Add("С батарей: " + Number(_batteryOutput) + " МВт");

    var resources = _lines[(int)Display.Resources];
    AddGasRows(resources);
    _stockKeys.Clear();
    _stockKeys.AddRange(_stock.Keys);
    _stockKeys.Sort(StringComparer.Ordinal);
    foreach (string id in _stockKeys)
        resources.Add(Quantity(id, _stock[id]) + " | " + StockName(id));
    if (_stockKeys.Count == 0)
        resources.Add("Инвентари пусты");

    var summary = _lines[(int)Display.Summary];
    summary.Add(_alerts.Count == 0 ? "Предупреждений нет" : _alerts[0]);
    summary.Add("Уран: " + Quantity(Uranium, Amount(Uranium)));
    summary.Add("Заряд: " + (_battery.Capacity > 0 ? Percent(_battery.Percent) : "нет батарей"));
    summary.Add("Генерация: " + Number(_generation) + " МВт");
    summary.Add("Артснаряды: " + Number(shellTotal) + " шт.");
    summary.Add("Лёд: " + Quantity(Ice, Amount(Ice)));
    AddGasRows(summary);
    for (int i = 1; i < _alerts.Count; i++)
        summary.Add(_alerts[i]);

    var alerts = _lines[(int)Display.Alerts];
    if (_alerts.Count == 0)
        alerts.Add("Активных предупреждений нет");
    else
        alerts.AddRange(_alerts);
}

void AddGasRows(List<string> lines)
{
    if (_hydrogen.Capacity > 0)
        lines.Add("H2: " + ReserveText(_hydrogen, "л"));
    if (_oxygen.Capacity > 0)
        lines.Add("O2: " + ReserveText(_oxygen, "л"));
}

void Publish()
{
    int written = 0;
    foreach (var panel in _panels)
    {
        if (panel.Closed || !panel.IsSameConstructAs(Me))
            continue;
        int view = FindView(panel.CustomName);
        if (view >= 0 && WritePanel(panel, (Display)view))
            written++;
    }

    Echo("Блоки: " + _baseBlockCount + " | инвентари: " + _inventoryCount);
    Echo("LCD обновлено: " + written + "/" + _panels.Count);
    if (_panels.Count == 0)
        Echo("Добавьте к имени ЖК-панели метку [MON].");
    Echo("Предупреждения: " + _alerts.Count);
    if (_alerts.Count > 0)
        Echo(_alerts[0]);
}

bool WritePanel(IMyTextPanel panel, Display view)
{
    bool showAlert = _alerts.Count > 0 && (view == Display.Summary || view == Display.Alerts);
    panel.ContentType = ContentType.TEXT_AND_IMAGE;
    panel.Alignment = TextAlignment.LEFT;
    panel.BackgroundColor = new Color(8, 17, 24);
    panel.FontColor = showAlert ? new Color(255, 183, 100) : new Color(187, 235, 227);

    float area = Math.Max(0.1f, 1f - panel.TextPadding / 50f);
    float width = panel.SurfaceSize.X * area;
    _measure.Clear().Append("Ш");
    float rowHeight = Math.Max(1f, panel.MeasureStringInPixels(_measure, panel.Font, panel.FontSize).Y);
    int rows = Math.Max(1, (int)(panel.SurfaceSize.Y * area / rowHeight) - 2);
    var lines = _lines[(int)view];
    int pages = Math.Max(1, (lines.Count + rows - 1) / rows);
    int page = (int)(_elapsed / PageSeconds % pages);
    string title = _titles[(int)view];
    if (showAlert)
        title = "!" + _alerts.Count + " | " + title;
    if (pages > 1)
        title = (page + 1) + "/" + pages + " | " + title;

    _screen.Clear().Append(FitLine(panel, title, width));
    int end = Math.Min(lines.Count, (page + 1) * rows);
    for (int i = page * rows; i < end; i++)
        _screen.Append('\n').Append(FitLine(panel, lines[i], width));

    return panel.WriteText(_screen);
}

string FitLine(IMyTextSurface panel, string line, float width)
{
    _measure.Clear().Append(line);
    if (panel.MeasureStringInPixels(_measure, panel.Font, panel.FontSize).X <= width)
        return line;

    int low = 0;
    int high = line.Length;
    while (high - low > 1)
    {
        int mid = (low + high) / 2;
        _measure.Clear().Append(line, 0, mid).Append("…");
        if (panel.MeasureStringInPixels(_measure, panel.Font, panel.FontSize).X <= width)
            low = mid;
        else
            high = mid;
    }
    return line.Substring(0, low) + "…";
}

int FindView(string name)
{
    for (int i = 0; i < _tags.Length; i++)
        if (name.IndexOf(_tags[i], StringComparison.OrdinalIgnoreCase) >= 0)
            return i;
    return -1;
}

double Amount(string id)
{
    double value;
    _stock.TryGetValue(id, out value);
    return value;
}

string ItemId(MyItemType item)
{
    string type = item.TypeId;
    if (type.StartsWith(BuilderPrefix, StringComparison.Ordinal))
        type = type.Substring(BuilderPrefix.Length);
    return type + "/" + item.SubtypeId;
}

string StockName(string id)
{
    int slash = id.IndexOf('/');
    string type = id.Substring(0, slash);
    string name = id.Substring(slash + 1);
    switch (name)
    {
        case "Ice": return "Лёд";
        case "LargeCalibreAmmo": return "Артиллерийские снаряды";
        case "Iron": name = "Железо"; break;
        case "Nickel": name = "Никель"; break;
        case "Cobalt": name = "Кобальт"; break;
        case "Silicon": name = "Кремний"; break;
        case "Silver": name = "Серебро"; break;
        case "Gold": name = "Золото"; break;
        case "Platinum": name = "Платина"; break;
        case "Magnesium": name = "Магний"; break;
        case "Uranium": name = "Уран"; break;
        case "Stone": name = type == "Ingot" ? "Гравий" : "Камень"; break;
        case "SteelPlate": name = "Стальные пластины"; break;
        case "Construction": name = "Строительные компоненты"; break;
        case "Computer": name = "Компьютеры"; break;
        case "Motor": name = "Моторы"; break;
    }

    switch (type)
    {
        case "Ore": return "Руда / " + name;
        case "Ingot": return "Слитки / " + name;
        case "Component": return "Компоненты / " + name;
        case "AmmoMagazine": return "Боеприпасы / " + name;
        default: return id;
    }
}

string Quantity(string id, double amount)
{
    bool mass = id.StartsWith("Ore/", StringComparison.OrdinalIgnoreCase) ||
        id.StartsWith("Ingot/", StringComparison.OrdinalIgnoreCase);
    return Number(amount) + (mass ? " кг" : " шт.");
}

string ReserveText(Reserve reserve, string unit)
{
    return reserve.Capacity > 0
        ? Percent(reserve.Percent) + " | " + Number(reserve.Stored) + " / " + Number(reserve.Capacity) + " " + unit
        : "нет батарей";
}

string Percent(double value)
{
    return value.ToString("0.#", System.Globalization.CultureInfo.InvariantCulture) + "%";
}

string Number(double value)
{
    return value.ToString("#,0.######", System.Globalization.CultureInfo.InvariantCulture).Replace(',', ' ');
}

string SingleLine(string value)
{
    return value.Replace('\r', ' ').Replace('\n', ' ');
}
