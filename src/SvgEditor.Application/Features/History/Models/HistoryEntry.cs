using SvgEditor.Web.Features.Canvas.Models;

namespace SvgEditor.Web.Features.History.Models;

internal sealed record HistoryEntry(string Description, SvgDocument Snapshot);
