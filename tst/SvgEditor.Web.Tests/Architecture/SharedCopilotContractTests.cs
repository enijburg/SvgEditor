using System.Text.Json;
using SvgEditor.Api.Contracts;

namespace SvgEditor.Web.Tests.Architecture;

[TestClass]
public sealed class SharedCopilotContractTests
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    [TestMethod]
    public void PlanAndApply_RoundtripAllTypedCommandsWithoutFieldDrift()
    {
        SvgCommand[] commands =
        [
            new SetFillCommand { ElementId = "r1", Fill = "#0000FF" },
            new SetStrokeCommand { ElementId = "r1", Stroke = "#123456", Width = 2.5 },
            new MoveElementCommand { ElementId = "r1", Dx = 10, Dy = -5 },
            new MoveSelectionCommand { Dx = 12, Dy = 0 },
            new AlignSelectionCommand { Alignment = "center" },
            new AddArrowBetweenSelectionCommand
            {
                SourceElementId = "r1", TargetElementId = "r2", Stroke = "#123456",
                StrokeWidth = 3.5, StrokeDashArray = "8 4", SourceAnchor = "left", TargetAnchor = "right"
            },
            new PlaceTextOnLineCommand { LineElementId = "line", TextElementId = "label" }
        ];
        var response = new PlanResponse
        {
            PlanId = new string('A', 64),
            Summary = "Example plan",
            Commands = commands,
            Validation = new ValidationInfo { IsValid = true, Issues = [] }
        };
        var json = JsonSerializer.Serialize(response, JsonOptions);
        using var wire = JsonDocument.Parse(json);
        var arrowJson = wire.RootElement.GetProperty("commands")[5];
        Assert.AreEqual("AddArrowBetweenSelection", arrowJson.GetProperty("type").GetString());
        Assert.AreEqual(3.5, arrowJson.GetProperty("strokeWidth").GetDouble());
        Assert.IsFalse(arrowJson.TryGetProperty("width", out _));

        var plan = JsonSerializer.Deserialize<PlanResponse>(json, JsonOptions);
        Assert.IsNotNull(plan);
        Assert.HasCount(commands.Length, plan.Commands);
        var apply = new ApplyRequest
        {
            PlanId = plan.PlanId,
            Commands = plan.Commands,
            DocumentVersion = "1",
            Context = new EditorContext
            {
                DocumentId = "document", DocumentVersion = "1",
                Canvas = new CanvasSize { Width = 100, Height = 100 },
                Selection = ["r1", "r2"], Elements = []
            }
        };
        var received = JsonSerializer.Deserialize<ApplyRequest>(JsonSerializer.Serialize(apply, JsonOptions), JsonOptions);
        Assert.IsNotNull(received);
        Assert.AreEqual(response.PlanId, received.PlanId);
        Assert.HasCount(commands.Length, received.Commands);
        for (var index = 0; index < commands.Length; index++)
            Assert.AreEqual(commands[index], received.Commands[index]);
    }

    [TestMethod]
    public void UnknownCommandDiscriminator_IsRejected()
    {
        const string json = """
            {"type":"UnknownCommand"}
            """;
        Assert.ThrowsExactly<JsonException>(() => JsonSerializer.Deserialize<SvgCommand>(json, JsonOptions));
    }

    [TestMethod]
    public void MissingRequiredCommandField_IsRejected()
    {
        const string json = """
            {"type":"SetStroke","elementId":"r1","stroke":"#123456"}
            """;
        Assert.ThrowsExactly<JsonException>(() => JsonSerializer.Deserialize<SvgCommand>(json, JsonOptions));
    }
}
