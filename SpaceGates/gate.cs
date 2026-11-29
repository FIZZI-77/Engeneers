private readonly Port[] ports;

public Program()
{
    ports = new[]
    {
        new Port(this, 3, "Угловая лампа 21", "Угловая лампа 22",
            "Коннектор 3 порт"),

        new Port(this, 1, "Угловая лампа 23", "Угловая лампа 24",
            "Коннектор 15"),
        
        new Port(this, 2, "Угловая лампа 25", "Угловая лампа 26",
            "Коннектор 13"),
        
        new Port(this, 4, "Угловая лампа 27", "Угловая лампа 28",
            "Коннектор 12")
    };

    Runtime.UpdateFrequency = UpdateFrequency.Once | UpdateFrequency.Update100;
}

public void Main()
{
    foreach (var port in ports)
        port.Update();
}

private class Port
{
    private readonly Program program;
    private readonly string label;
    private readonly string rightLightName;
    private readonly string leftLightName;
    private readonly string connectorName;
    private readonly string connectorTag;

    private readonly IMyLightingBlock rightLight;
    private readonly IMyLightingBlock leftLight;
    private IMyShipConnector connector;

    public Port(Program program, int number, string rightLightName,
        string leftLightName, string connectorName, string connectorTag = null)
    {
        this.program = program;
        this.rightLightName = rightLightName;
        this.leftLightName = leftLightName;
        this.connectorName = connectorName;
        this.connectorTag = connectorTag;
        label = "Порт " + number + ": ";

        rightLight = program.GridTerminalSystem.GetBlockWithName(rightLightName)
            as IMyLightingBlock;
        leftLight = program.GridTerminalSystem.GetBlockWithName(leftLightName)
            as IMyLightingBlock;
    }

    public void Update()
    {
        if (rightLight == null)
            program.Echo(label + "не найдена лампа [" + rightLightName + "]");

        if (leftLight == null)
            program.Echo(label + "не найдена лампа [" + leftLightName + "]");

        if (connector == null || !program.GridTerminalSystem.CanAccess(connector))
            connector = FindConnector();

        if (connector == null)
            return;

        VRageMath.Color color;
        string status;

        switch (connector.Status)
        {
            case MyShipConnectorStatus.Connected:
                color = VRageMath.Color.Red;
                status = "корабль пристыкован";
                break;

            case MyShipConnectorStatus.Connectable:
                color = VRageMath.Color.Yellow;
                status = "готов к стыковке";
                break;

            default:
                color = VRageMath.Color.Lime;
                status = "свободен";
                break;
        }

        program.Echo(label + connector.CubeGrid.CustomName
            + " / " + connector.CustomName + " — " + status);

        var dockedConnector = connector.OtherConnector;
        if (dockedConnector != null)
        {
            program.Echo(label + "коннектор корабля — "
                + dockedConnector.CubeGrid.CustomName + " / "
                + dockedConnector.CustomName);
        }

        if (rightLight == null || leftLight == null)
            return;

        rightLight.Color = color;
        leftLight.Color = color;
        rightLight.Enabled = true;
        leftLight.Enabled = true;
    }

    private IMyShipConnector FindConnector()
    {
        IMyTerminalBlock match;

        if (string.IsNullOrEmpty(connectorTag))
        {
            match = program.GridTerminalSystem.GetBlockWithName(connectorName);
        }
        else
        {
            match = null;
            var blocks = new List<IMyTerminalBlock>();
            program.GridTerminalSystem.GetBlocks(blocks);

            foreach (var block in blocks)
            {
                if (!(block.CustomData ?? "").Contains(connectorTag))
                    continue;

                if (match != null)
                {
                    program.Echo(label + "метка " + connectorTag
                        + " стоит на нескольких блоках");
                    return null;
                }

                match = block;
            }
        }

        if (match == null)
        {
            string search = connectorTag ?? "[" + connectorName + "]";
            program.Echo(label + "не найден блок " + search);
            return null;
        }

        var foundConnector = match as IMyShipConnector;
        if (foundConnector == null)
            program.Echo(label + "[" + match.CustomName + "] имеет другой тип блока");

        return foundConnector;
    }
}