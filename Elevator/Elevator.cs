// Вставьте весь файл в редактор Programmable Block.
// Группы поршней: Elevator Left и Elevator Right.
// Аргументы кнопок: -2, -1, 1, 2. Команды в терминале: status, stop, reload.

const string SettingsSection = "Elevator";
const int PistonsPerSide = 5;
const float PistonSpeed = 0.25f;       // До 1,25 м/с на платформе при равном ходе.
const float FloorTolerance = 0.05f;   // Допуск по высоте каждой стороны, в метрах.
const float MaxHeightDifference = 0.25f;
const double BoardingSeconds = 3.0;
const double StallSeconds = 8.0;
const float MinProgress = 0.005f;

readonly string[] _floorNames = { "-2", "-1", "1", "2" };
readonly float[] _floorHeights = new float[4];
readonly List<IMyPistonBase> _pistons = new List<IMyPistonBase>();
readonly Queue<int> _requests = new Queue<int>();
readonly float[] _positions = new float[2 * PistonsPerSide];
readonly float[] _targets = new float[2 * PistonsPerSide];

int _destination = -1;
float _leftStroke;
float _rightStroke;
float _speedLimit;
float _progressError;
double _progressTime;
double _boardingTime;
string _fault;

public Program()
{
    if (string.IsNullOrWhiteSpace(Me.CustomData))
        Me.CustomData = "[Elevator]\nFloor-2=0\nFloor-1=5\nFloor1=10\nFloor2=15\n";

    Reload();
    Report();
}

public void Main(string argument, UpdateType updateSource)
{
    string command = (argument ?? "").Trim().ToLowerInvariant();
    if (command == "stop")
    {
        Stop();
        Echo("Движение остановлено. Очередь очищена.");
    }
    else if (command == "reload")
    {
        Reload();
    }
    else if (_fault == null)
    {
        int floor = Array.IndexOf(_floorNames, command);
        if (floor >= 0)
            RequestFloor(floor);
        else if (command != "" && command != "status")
            Echo("Команды: -2, -1, 1, 2, status, stop, reload.");

        double elapsed = Runtime.TimeSinceLastRun.TotalSeconds;
        if (_destination >= 0)
            Drive(elapsed);
        else
        {
            _boardingTime = Math.Max(0, _boardingTime - elapsed);
            if (_boardingTime == 0 && _requests.Count > 0)
                StartTrip(_requests.Dequeue());
        }
    }

    Runtime.UpdateFrequency = _destination >= 0 || _boardingTime > 0
        ? UpdateFrequency.Update10
        : UpdateFrequency.None;
    Report();
}

void RequestFloor(int floor)
{
    if (floor == _destination || _requests.Contains(floor))
        return;

    float left, right;
    if (_destination < 0 && ReadHeights(out left, out right) && AtHeight(_floorHeights[floor], left, right))
        return;

    _requests.Enqueue(floor);
}

void Reload()
{
    Stop();
    _fault = null;
    _pistons.Clear();

    var left = new List<IMyPistonBase>();
    var right = new List<IMyPistonBase>();
    if (!ReadGroup("Elevator Left", left) || !ReadGroup("Elevator Right", right))
        return;

    var ids = new HashSet<long>();
    foreach (var side in new[] { left, right })
    {
        foreach (var piston in side)
        {
            if (!ids.Add(piston.EntityId))
            {
                Fail("Поршень указан в обеих группах: " + piston.CustomName);
                return;
            }
        }
    }

    _pistons.AddRange(left);
    _pistons.AddRange(right);
    HaltPistons();

    _leftStroke = 0;
    _rightStroke = 0;
    _speedLimit = PistonSpeed;
    for (int i = 0; i < _pistons.Count; i++)
    {
        var piston = _pistons[i];
        float stroke = piston.HighestPosition - piston.LowestPosition;
        if (i < PistonsPerSide)
            _leftStroke += stroke;
        else
            _rightStroke += stroke;
        _speedLimit = Math.Min(_speedLimit, piston.MaxVelocity);
    }

    var settings = new MyIni();
    MyIniParseResult parseResult;
    if (!settings.TryParse(Me.CustomData, out parseResult))
    {
        Fail("Ошибка в Custom Data: " + parseResult);
        return;
    }

    float maxHeight = Math.Min(_leftStroke, _rightStroke);
    if (maxHeight <= 0 || _speedLimit <= 0)
    {
        Fail("У поршней нет доступного хода или скорости.");
        return;
    }

    for (int i = 0; i < _floorNames.Length; i++)
    {
        string key = "Floor" + _floorNames[i];
        float height = (float)settings.Get(SettingsSection, key).ToDouble(double.NaN);
        if (!(height >= 0 && height <= maxHeight))
        {
            Fail(string.Format("Задайте {0} от 0 до {1:0.###} м в Custom Data.", key, maxHeight));
            return;
        }
        if (i > 0 && height - _floorHeights[i - 1] <= 2 * FloorTolerance)
        {
            Fail("Высоты этажей должны возрастать снизу вверх с шагом больше 0,10 м.");
            return;
        }
        _floorHeights[i] = height;
    }
}

bool ReadGroup(string name, List<IMyPistonBase> pistons)
{
    var group = GridTerminalSystem.GetBlockGroupWithName(name);
    if (group != null)
        group.GetBlocksOfType(pistons, piston => piston.IsSameConstructAs(Me));

    if (pistons.Count == PistonsPerSide)
        return true;

    Fail(string.Format("В группе {0} должно быть {1} поршней лифта. Найдено {2}.",
        name, PistonsPerSide, pistons.Count));
    return false;
}

void StartTrip(int floor)
{
    float left, right;
    if (!MeasureForMotion(out left, out right))
        return;

    float height = _floorHeights[floor];
    if (AtHeight(height, left, right))
    {
        _boardingTime = BoardingSeconds;
        return;
    }

    for (int i = 0; i < _pistons.Count; i++)
    {
        var piston = _pistons[i];
        float sideStroke = i < PistonsPerSide ? _leftStroke : _rightStroke;
        float stroke = piston.HighestPosition - piston.LowestPosition;
        float target = Math.Min(piston.HighestPosition, piston.LowestPosition + stroke * (height / sideStroke));
        _targets[i] = target;

        // Сначала освободить прежний ограничитель и затем задать конечную точку.
        if (target >= _positions[i])
        {
            piston.MinLimit = piston.LowestPosition;
            piston.MaxLimit = target;
        }
        else
        {
            piston.MaxLimit = piston.HighestPosition;
            piston.MinLimit = target;
        }
    }

    _destination = floor;
    _progressError = LargestError();
    _progressTime = 0;
    SetSpeeds(_progressError);
}

void Drive(double elapsed)
{
    float left, right;
    if (!MeasureForMotion(out left, out right))
        return;

    if (AtHeight(_floorHeights[_destination], left, right))
    {
        HaltPistons();
        _destination = -1;
        _boardingTime = BoardingSeconds;
        return;
    }

    float error = LargestError();
    _progressTime += elapsed;
    if (_progressError - error >= MinProgress)
    {
        _progressError = error;
        _progressTime = 0;
    }
    if (_progressTime >= StallSeconds)
    {
        Fail("Поршни перестали приближаться к цели.");
        return;
    }

    SetSpeeds(error);
}

float LargestError()
{
    float error = 0;
    for (int i = 0; i < _pistons.Count; i++)
        error = Math.Max(error, Math.Abs(_targets[i] - _positions[i]));
    return error;
}

void SetSpeeds(float largestError)
{
    // Общий коэффициент синхронизирует суммарный ход обеих сторон.
    // Перед этажом он также снижает скорость всех поршней.
    float gain = largestError > _speedLimit ? _speedLimit / largestError : 1f;
    for (int i = 0; i < _pistons.Count; i++)
        _pistons[i].Velocity = (_targets[i] - _positions[i]) * gain;
}

bool MeasureForMotion(out float left, out float right)
{
    left = 0;
    right = 0;
    foreach (var piston in _pistons)
    {
        if (piston.Closed)
        {
            Fail("Поршень удалён. Проверьте группы.");
            return false;
        }
        if (!piston.IsWorking || !piston.IsAttached || !piston.IsSameConstructAs(Me))
        {
            Fail("Поршень недоступен или отсоединён: " + piston.CustomName);
            return false;
        }
    }

    ReadHeights(out left, out right);
    if (Math.Abs(left - right) <= MaxHeightDifference)
        return true;

    Fail("Разница хода левой и правой сторон превысила 0,25 м.");
    return false;
}

bool ReadHeights(out float left, out float right)
{
    left = 0;
    right = 0;
    if (_pistons.Count != 2 * PistonsPerSide)
        return false;

    for (int i = 0; i < _pistons.Count; i++)
    {
        var piston = _pistons[i];
        if (piston.Closed)
            return false;

        _positions[i] = piston.CurrentPosition;
        float extension = _positions[i] - piston.LowestPosition;
        if (i < PistonsPerSide)
            left += extension;
        else
            right += extension;
    }
    return true;
}

bool AtHeight(float height, float left, float right)
{
    return Math.Abs(left - height) <= FloorTolerance && Math.Abs(right - height) <= FloorTolerance;
}

void HaltPistons()
{
    foreach (var piston in _pistons)
    {
        if (!piston.Closed)
            piston.Velocity = 0;
    }
}

void Stop()
{
    HaltPistons();
    _requests.Clear();
    _destination = -1;
    _boardingTime = 0;
}

void Fail(string message)
{
    Stop();
    _fault = message;
}

void Report()
{
    float left, right;
    bool measured = ReadHeights(out left, out right);
    if (measured)
        Echo(string.Format("Ход: слева {0:0.000} м, справа {1:0.000} м", left, right));

    if (_fault != null)
    {
        Echo("Остановлено: " + _fault);
        Echo("После исправления запустите reload.");
        return;
    }

    if (_destination >= 0)
        Echo("Едем на этаж " + _floorNames[_destination]);
    else if (measured)
    {
        string location = "Между этажами";
        for (int i = 0; i < _floorNames.Length; i++)
        {
            if (AtHeight(_floorHeights[i], left, right))
            {
                location = "Этаж " + _floorNames[i];
                break;
            }
        }
        Echo(location);
    }

    if (_boardingTime > 0)
        Echo(string.Format("Пауза на посадку: {0:0.0} с", _boardingTime));
    if (_requests.Count > 0)
        Echo("Этажей в очереди: " + _requests.Count);
}
