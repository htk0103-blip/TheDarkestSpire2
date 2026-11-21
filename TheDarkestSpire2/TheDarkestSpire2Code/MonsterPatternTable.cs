using System.Globalization;
using System.IO.Compression;
using System.Xml.Linq;

namespace TheDarkestSpire2.TheDarkestSpire2Code;

// ============================================================================
//  몬스터 공격 패턴 표 (MonsterPatterns.xlsx) 읽기
//  - 파일 위치: 게임 폴더\mods\TheDarkestSpire2\MonsterPatterns.xlsx (모드 dll 옆)
//  - 시트 3장: "2인", "3인", "4인" → 전투의 플레이어 수에 맞는 시트만 사용
//  - 각 시트에서 '몬스터 ID' 머리글이 있는 줄 아래가 데이터 (위쪽 안내 문구는 무시)
//  - 파일이 바뀌면 다음 몬스터 의도 결정 때 자동으로 다시 읽음 (게임 재시작 불필요)
//  - 엑셀로 파일을 열어 둔 상태에서도 읽기 가능
//  - 멀티플레이: 모든 플레이어가 같은 파일을 가지고 있어야 함 (다르면 공격 대상이 어긋남)
//
//  열은 '머리글 이름'으로 찾음 → 참고용 열을 중간에 추가/삭제/순서 변경해도 됨
//    필수: 몬스터 ID, 기술 ID
//    선택: 피해 배수, 공격 위치, 방식(고정/무작위), 무작위 대상 수 (나머지 열은 무시)
//  공격 위치는 두 가지로 적을 수 있음 (같이 써도 됨)
//    1) '공격 위치' 열에 1,2,3 처럼 글자로
//    2) 머리글이 숫자(1~4)인 열마다 칸에 v 표시 (예: 머리글 4 | 3 | 2 | 1)
//       → 비어 있지 않으면 표시로 봄 (v, O, ✓, 1 등). x / 0 / - 는 표시 아님
//  빈칸 규칙:
//    - 공격 위치와 피해 배수가 빈칸(또는 배수 1) → 원래 게임대로 (방식만 적혀 있어도 무시)
//    - 공격 위치만 빈칸 → 전체 위치(1~인원수) 공격
//    - 방식 빈칸 → 고정 / 피해 배수 빈칸 → 1 / 무작위 대상 수 빈칸 → 1
// ============================================================================
public enum PatternMode { Fixed, Random }

public sealed class MonsterPatternRule
{
    public string MonsterId = "";
    public string MoveId = "";
    public decimal Multiplier = 1m;
    public List<int> Positions = new();
    public PatternMode Mode = PatternMode.Fixed;
    public int RandomCount = 1;
    public string Source = ""; // 로그용 "4인!A7"
}

public static class MonsterPatternTable
{
    public const string FileName = "MonsterPatterns.xlsx";

    // 플레이어 수 → (몬스터|기술 → 규칙)
    static Dictionary<int, Dictionary<string, MonsterPatternRule>> _rules = new();
    static DateTime _loadedWriteTime = DateTime.MinValue;
    static string? _loadedPath;
    static bool _warnedMissing;

    /// <summary>비교용 이름 정리: 대문자, 밑줄/공백 제거, 끝의 MOVE 제거</summary>
    public static string Normalize(string? id)
    {
        if (string.IsNullOrWhiteSpace(id)) return "";
        var s = new string(id.Where(ch => ch != '_' && ch != ' ' && ch != '-').ToArray()).ToUpperInvariant();
        if (s.EndsWith("MOVE") && s.Length > 4) s = s[..^4];
        return s;
    }

    static string Key(string monsterId, string moveId) => Normalize(monsterId) + "|" + Normalize(moveId);

    /// <summary>해당 플레이어 수/몬스터/기술의 규칙 (없으면 null)</summary>
    public static MonsterPatternRule? Find(int playerCount, string monsterId, string moveId)
    {
        ReloadIfChanged();
        if (!_rules.TryGetValue(playerCount, out var map)) return null;
        return map.TryGetValue(Key(monsterId, moveId), out var rule) ? rule : null;
    }

    static string? FindPath()
    {
        var candidates = new List<string>();
        try
        {
            var dir = Path.GetDirectoryName(typeof(MonsterPatternTable).Assembly.Location);
            if (!string.IsNullOrEmpty(dir)) candidates.Add(Path.Combine(dir, FileName));
        }
        catch { /* 어셈블리 위치를 모르면 아래 경로 사용 */ }
        try
        {
            var exeDir = Path.GetDirectoryName(Godot.OS.GetExecutablePath());
            if (!string.IsNullOrEmpty(exeDir)) candidates.Add(Path.Combine(exeDir, "mods", MainFile.ModId, FileName));
        }
        catch { /* 무시 */ }
        return candidates.FirstOrDefault(File.Exists);
    }

    static void ReloadIfChanged()
    {
        string? path = FindPath();
        if (path == null)
        {
            if (!_warnedMissing)
            {
                MainFile.Logger.Warn($"[패턴] {FileName} 파일이 없어 몬스터 패턴 변경 없이 원래대로 동작합니다.");
                _warnedMissing = true;
            }
            _rules = new();
            _loadedPath = null;
            return;
        }
        _warnedMissing = false;

        DateTime writeTime;
        try { writeTime = File.GetLastWriteTimeUtc(path); }
        catch { return; }
        if (path == _loadedPath && writeTime == _loadedWriteTime) return;

        try
        {
            _rules = Load(path);
            _loadedPath = path;
            _loadedWriteTime = writeTime;
            MainFile.Logger.Info($"[패턴] {FileName} 읽음: " +
                string.Join(", ", _rules.OrderBy(k => k.Key).Select(k => $"{k.Key}인 {k.Value.Count}개")));
        }
        catch (Exception e)
        {
            // 엑셀이 저장 중이라 잠깐 못 읽는 경우 등: 이전 표를 그대로 쓰고 다음에 다시 시도
            MainFile.Logger.Warn($"[패턴] {FileName} 읽기 실패 (이전 내용 유지): {e.Message}");
        }
    }

    // ------------------------------------------------------------------------
    //  xlsx 직접 읽기 (xlsx = zip 안의 XML 파일들)
    // ------------------------------------------------------------------------
    static readonly XNamespace Main = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
    static readonly XNamespace RelNs = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
    static readonly XNamespace PkgRel = "http://schemas.openxmlformats.org/package/2006/relationships";

    static Dictionary<int, Dictionary<string, MonsterPatternRule>> Load(string path)
    {
        var result = new Dictionary<int, Dictionary<string, MonsterPatternRule>>();
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var zip = new ZipArchive(stream, ZipArchiveMode.Read);

        var shared = ReadSharedStrings(zip);
        var workbook = ReadXml(zip, "xl/workbook.xml") ?? throw new InvalidDataException("workbook.xml 없음");
        var rels = ReadXml(zip, "xl/_rels/workbook.xml.rels");
        var relTargets = rels?.Root?.Elements(PkgRel + "Relationship")
            .ToDictionary(r => (string?)r.Attribute("Id") ?? "", r => (string?)r.Attribute("Target") ?? "")
            ?? new Dictionary<string, string>();

        foreach (var sheet in workbook.Root!.Element(Main + "sheets")?.Elements(Main + "sheet") ?? Enumerable.Empty<XElement>())
        {
            string name = (string?)sheet.Attribute("name") ?? "";
            int playerCount = ParsePlayerCount(name);
            if (playerCount < 2) continue; // "2인/3인/4인" 이 아닌 시트는 무시

            string rid = (string?)sheet.Attribute(RelNs + "id") ?? "";
            if (!relTargets.TryGetValue(rid, out var target)) continue;
            string entry = target.StartsWith("/") ? target.TrimStart('/') : "xl/" + target;
            var sheetXml = ReadXml(zip, entry);
            if (sheetXml == null) continue;

            var map = new Dictionary<string, MonsterPatternRule>();
            ReadSheet(sheetXml, shared, name, playerCount, map);
            result[playerCount] = map;
        }
        return result;
    }

    static int ParsePlayerCount(string sheetName)
    {
        var digits = new string(sheetName.TakeWhile(char.IsDigit).ToArray());
        return int.TryParse(digits, out int n) ? n : 0;
    }

    static XDocument? ReadXml(ZipArchive zip, string entryName)
    {
        var entry = zip.GetEntry(entryName) ?? zip.Entries.FirstOrDefault(e => e.FullName.Equals(entryName, StringComparison.OrdinalIgnoreCase));
        if (entry == null) return null;
        using var s = entry.Open();
        return XDocument.Load(s);
    }

    static List<string> ReadSharedStrings(ZipArchive zip)
    {
        var list = new List<string>();
        var doc = ReadXml(zip, "xl/sharedStrings.xml");
        if (doc?.Root == null) return list;
        foreach (var si in doc.Root.Elements(Main + "si"))
        {
            // 일반 글자(<t>)와 서식이 섞인 글자(<r><t>)를 모두 이어 붙임
            list.Add(string.Concat(si.Descendants(Main + "t").Select(t => t.Value)));
        }
        return list;
    }

    static void ReadSheet(XDocument sheetXml, List<string> shared, string sheetName, int playerCount,
        Dictionary<string, MonsterPatternRule> map)
    {
        var rows = sheetXml.Root?.Element(Main + "sheetData")?.Elements(Main + "row") ?? Enumerable.Empty<XElement>();
        Dictionary<string, int>? header = null; // 머리글 이름 → 열 번호
        int colMonster = -1, colMove = -1, colMult = -1, colPos = -1, colMode = -1, colCount = -1;
        var positionColumns = new Dictionary<int, int>(); // 열 번호 → 위치 번호 (머리글이 숫자 1~4인 열)

        foreach (var row in rows)
        {
            var cells = new Dictionary<int, string>();
            foreach (var c in row.Elements(Main + "c"))
            {
                int col = ColumnIndex((string?)c.Attribute("r"));
                if (col < 0) continue;
                cells[col] = CellText(c, shared).Trim();
            }
            string Get(int col) => col >= 0 && cells.TryGetValue(col, out var v) ? v : "";

            if (header == null)
            {
                // '몬스터 ID' 칸이 있는 줄 = 머리글
                if (!cells.Values.Any(v => Compact(v) == "몬스터ID")) continue;
                header = new Dictionary<string, int>(StringComparer.Ordinal);
                foreach (var kv in cells.Where(kv => kv.Value != "").OrderBy(kv => kv.Key))
                {
                    header.TryAdd(Compact(kv.Value), kv.Key); // 같은 머리글이 두 번이면 왼쪽 것 사용
                }
                colMonster = FindColumn(header, "몬스터ID");
                colMove = FindColumn(header, "기술ID");
                colMult = FindColumn(header, "피해배수");
                colPos = FindColumn(header, "공격위치");
                colMode = FindColumn(header, "방식");
                colCount = FindColumn(header, "무작위대상수");
                // 위치별 체크 열: 머리글이 1~4 숫자인 열 (예: 4 | 3 | 2 | 1, 칸에 v 표시)
                foreach (var kv in cells)
                {
                    if (double.TryParse(kv.Value, NumberStyles.Float, CultureInfo.InvariantCulture, out double hp)
                        && hp >= 1 && hp <= 4 && hp == Math.Floor(hp))
                    {
                        positionColumns[kv.Key] = (int)hp;
                    }
                }
                if (colMove < 0) MainFile.Logger.Warn($"[패턴] {sheetName}: '기술 ID' 머리글이 없음");
                continue;
            }

            string monster = Get(colMonster), move = Get(colMove);
            if (monster == "" || move == "" || monster.StartsWith("#")) continue;
            string where = $"{sheetName}!{(string?)row.Attribute("r")}행";
            string multText = Get(colMult), posText = Get(colPos), modeText = Get(colMode);
            // 위치별 체크 열에 표시된 위치들을 '공격 위치' 글자로 합침 (두 방식 함께 써도 됨)
            var checkedPositions = positionColumns
                .Where(pc => IsChecked(Get(pc.Key)))
                .Select(pc => pc.Value)
                .OrderBy(pos => pos)
                .ToList();
            if (checkedPositions.Count > 0)
            {
                posText = string.Join(",", new[] { posText }.Where(t => t != "").Concat(checkedPositions.Select(pos => pos.ToString())));
            }

            var rule = new MonsterPatternRule { MonsterId = monster, MoveId = move, Source = where };

            if (multText != "")
            {
                if (!decimal.TryParse(multText, NumberStyles.Float, CultureInfo.InvariantCulture, out rule.Multiplier) || rule.Multiplier < 0)
                {
                    MainFile.Logger.Warn($"[패턴] {where}: 피해 배수 '{multText}' 를 읽을 수 없어 1로 사용");
                    rule.Multiplier = 1m;
                }
            }

            // 위치·방식이 빈칸이고 배수도 1이면 원래 게임과 같음 → 규칙 없음
            // (방식만 적혀 있고 위치·배수가 없는 줄도 아직 안 채운 줄로 봄 → 화살표 없음)
            if (posText == "" && rule.Multiplier == 1m) continue;

            foreach (var part in posText.Split(new[] { ',', '，', '·', '/', ' ', ';' }, StringSplitOptions.RemoveEmptyEntries))
            {
                if (double.TryParse(part, NumberStyles.Float, CultureInfo.InvariantCulture, out double p) && p >= 1 && p <= 4)
                {
                    int pos = (int)p;
                    if (!rule.Positions.Contains(pos)) rule.Positions.Add(pos);
                }
                else MainFile.Logger.Warn($"[패턴] {where}: 공격 위치 '{part}' 무시 (1~4만 가능)");
            }
            if (rule.Positions.Count == 0)
            {
                // 공격 위치 빈칸 → 전체 위치
                for (int i = 1; i <= playerCount; i++) rule.Positions.Add(i);
            }

            rule.Mode = modeText is "무작위" or "랜덤" || modeText.Equals("random", StringComparison.OrdinalIgnoreCase)
                ? PatternMode.Random : PatternMode.Fixed;

            if (rule.Mode == PatternMode.Random)
            {
                string count = Get(colCount);
                rule.RandomCount = double.TryParse(count, NumberStyles.Float, CultureInfo.InvariantCulture, out double n) ? (int)n : 1;
                rule.RandomCount = Math.Clamp(rule.RandomCount, 1, rule.Positions.Count);
            }

            map[Key(monster, move)] = rule; // 같은 기술이 두 줄이면 아래 줄 사용
        }
        if (header == null) MainFile.Logger.Warn($"[패턴] {sheetName}: '몬스터 ID' 머리글을 찾지 못함");
    }

    /// <summary>머리글 비교용: 공백 제거</summary>
    static string Compact(string s) => new string(s.Where(ch => !char.IsWhiteSpace(ch)).ToArray());

    /// <summary>머리글이 key와 같거나 key로 시작하는 열 (예: "피해 배수 (참고)"도 인정). 없으면 -1</summary>
    /// <summary>위치 체크 칸이 '표시됨'인지: 비어 있지 않고 x/X/0/-/✗ 가 아니면 표시로 봄 (v, V, O, ✓, 1 등)</summary>
    static bool IsChecked(string value) =>
        value != "" && value is not ("x" or "X" or "0" or "-" or "✗" or "×");

    static int FindColumn(Dictionary<string, int> header, string key)
    {
        if (header.TryGetValue(key, out int col)) return col;
        foreach (var kv in header.OrderBy(kv => kv.Value))
        {
            if (kv.Key.StartsWith(key, StringComparison.Ordinal)) return kv.Value;
        }
        return -1;
    }

    static string CellText(XElement c, List<string> shared)
    {
        string type = (string?)c.Attribute("t") ?? "";
        if (type == "inlineStr") return string.Concat(c.Descendants(Main + "t").Select(t => t.Value));
        string v = c.Element(Main + "v")?.Value ?? "";
        if (type == "s" && int.TryParse(v, out int idx) && idx >= 0 && idx < shared.Count) return shared[idx];
        return v; // 숫자, 수식 결과 문자열
    }

    /// <summary>"B12" → 1 (A=0)</summary>
    static int ColumnIndex(string? cellRef)
    {
        if (string.IsNullOrEmpty(cellRef)) return -1;
        int col = 0, i = 0;
        while (i < cellRef.Length && char.IsLetter(cellRef[i]))
        {
            col = col * 26 + (char.ToUpperInvariant(cellRef[i]) - 'A' + 1);
            i++;
        }
        return col - 1;
    }
}
