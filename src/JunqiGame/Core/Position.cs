using System.Globalization;
using System.Text.Json.Serialization;

namespace JunqiGame.Core;

public readonly record struct Position(int Col, int Row)
{
    public const int BoardCols = 5;
    public const int BoardRows = 12;

    [JsonIgnore]
    public bool IsValid => Col >= 0 && Col < BoardCols && Row >= 0 && Row < BoardRows;

    [JsonIgnore]
    public char ColLetter => (char)('A' + Col);

    [JsonIgnore]
    public int ColNumber => Col + 1;

    [JsonIgnore]
    public int RowNumber => Row + 1;

    /// <summary>
    /// 返回简洁纯数字 (X, Y) 坐标，如 2，1、3，2、4，12（X 为列 1~5 在前，Y 为行 1~12 在后）。
    /// </summary>
    public string ToCoordString() => IsValid ? $"{ColNumber}，{RowNumber}" : "无效坐标";

    public static bool TryParse(string? text, out Position position)
    {
        position = default;
        if (string.IsNullOrWhiteSpace(text))
            return false;

        string trimmed = text.Trim();

        // 1. 简洁纯数字 (X, Y) 逗号格式："{col},{row}" 或 "{col}，{row}"
        int sepIdx = trimmed.IndexOfAny([',', '，']);
        if (sepIdx >= 0)
        {
            if (trimmed.IndexOfAny([',', '，'], sepIdx + 1) >= 0)
                return false;

            string colPart = trimmed[..sepIdx].Trim();
            string rowPart = trimmed[(sepIdx + 1)..].Trim();
            if (int.TryParse(colPart, NumberStyles.None, CultureInfo.InvariantCulture, out int xCol) &&
                xCol >= 1 && xCol <= BoardCols &&
                int.TryParse(rowPart, NumberStyles.None, CultureInfo.InvariantCulture, out int yRow) &&
                yRow >= 1 && yRow <= BoardRows)
            {
                position = new Position(xCol - 1, yRow - 1);
                return true;
            }
            return false;
        }

        // 2. 兼容“X行Y列”格式（如 "1行2列"、"12行4列"）
        int rowMarker = trimmed.IndexOf('行');
        if (rowMarker > 0 && trimmed.EndsWith('列'))
        {
            string rowPart = trimmed[..rowMarker];
            string colPart = trimmed[(rowMarker + 1)..^1];
            if (int.TryParse(rowPart, NumberStyles.None, CultureInfo.InvariantCulture, out int parsedRow) &&
                parsedRow >= 1 && parsedRow <= BoardRows &&
                int.TryParse(colPart, NumberStyles.None, CultureInfo.InvariantCulture, out int parsedCol) &&
                parsedCol >= 1 && parsedCol <= BoardCols)
            {
                position = new Position(parsedCol - 1, parsedRow - 1);
                return true;
            }
            return false;
        }

        // 3. 兼容旧版字母列+数字行格式（如 "B1"、"D12"），确保已保存的自定义阵型可正常加载
        string upper = trimmed.ToUpperInvariant();
        if (upper.Length < 2 || upper.Length > 3)
            return false;

        char colChar = upper[0];
        if (colChar < 'A' || colChar > 'E')
            return false;

        if (!int.TryParse(upper[1..], NumberStyles.None, CultureInfo.InvariantCulture, out int rowNum) ||
            rowNum < 1 || rowNum > BoardRows)
            return false;

        position = new Position(colChar - 'A', rowNum - 1);
        return true;
    }

    public override string ToString() => ToCoordString();
}
