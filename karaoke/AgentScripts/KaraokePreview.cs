using UnityEngine;
using Karaoke;
using Karaoke.EditorTools;

// Play 中の確認用。楽曲アセットは変更せず、複製に JSON の音程バーと仮の歌詞を入れて再生する。
public static class KaraokePreview
{
    const string TestLyrics =
        "{空|そら}の{向|む}こうへ{歩|ある}いてゆこう\n" +
        "『きっと{大丈夫|だいじょうぶ}!』\n" +
        "{風|かぜ}に{乗|の}せて{歌|うた}をうたえば\n" +
        "{遠|とお}い{街|まち}まで{届|とど}くはずさ\n" +
        "ひかりの{中|なか}で{手|て}を{振|ふ}るよ\n" +
        "またあしたもここで{会|あ}おう\n" +
        "{夢|ゆめ}のつづきを{描|えが}いてゆこう\n" +
        "どこまでもずっと\n" +
        "{君|きみ}とならきっと{行|い}ける\n" +
        "{新|あたら}しい{朝|あさ}がくるまで";

    public static string Run(float seekTo)
    {
        var player = Object.FindAnyObjectByType<KaraokePlayer>();
        var json = UnityEditor.AssetDatabase.LoadAssetAtPath<TextAsset>("Assets/KARAOKE/Audio/Mid/manmos.json");
        var result = NoteJsonImporter.Import(json.text, new NoteJsonImporter.Settings());

        var song = Object.Instantiate(player.song);
        song.notes = result.notes;
        song.lines = LyricParser.Parse(TestLyrics);
        var r = LyricTimingAssigner.Assign(song);

        player.Load(song);
        player.Play();
        player.Seek(seekTo);
        return $"notes={song.notes.Count} lines={song.lines.Count} mora={r.moraCount} firstLine={song.lines[0].Start:0.00}";
    }
}
