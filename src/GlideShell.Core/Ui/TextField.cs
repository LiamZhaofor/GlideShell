namespace GlideShell.Core.Ui;

/// <summary>
/// 单行文本输入框的编辑状态：文字、光标位置、能输入多少字。纯逻辑，不画、不碰系统——
/// 设置窗口自己画这一格（以前用系统的 EDIT 子窗口，在 Mica + 自绘窗口里字的颜色和透明度不对，几乎看不见）。
/// </summary>
public sealed class TextField
{
    public const int DefaultMaxLength = 48;

    public TextField(string text = "", int maxLength = DefaultMaxLength)
    {
        MaxLength = Math.Max(1, maxLength);
        Text = Clip(Sanitize(text));
        Caret = Text.Length;
    }

    /// <summary>最多能输入多少字（超出部分丢掉）。</summary>
    public int MaxLength { get; }

    public string Text { get; private set; }

    /// <summary>光标在 <see cref="Text"/> 里的位置（0 = 最前，<see cref="Text"/> 的长度 = 最后）。</summary>
    public int Caret { get; private set; }

    public bool IsEmpty => Text.Length == 0;

    /// <summary>在光标处插入一段文字（粘贴也走这里），返回内容是否变了。</summary>
    public bool Insert(string s)
    {
        string clean = Sanitize(s);
        if (clean.Length == 0) return false;
        int room = MaxLength - Text.Length;
        if (room <= 0) return false;
        if (clean.Length > room) clean = clean[..room];
        Text = Text[..Caret] + clean + Text[Caret..];
        Caret += clean.Length;
        return true;
    }

    /// <summary>删掉光标前一个字（Backspace），返回是否删了。</summary>
    public bool Backspace()
    {
        if (Caret == 0) return false;
        Text = Text[..(Caret - 1)] + Text[Caret..];
        Caret--;
        return true;
    }

    /// <summary>删掉光标处的字（Delete），返回是否删了。</summary>
    public bool DeleteForward()
    {
        if (Caret >= Text.Length) return false;
        Text = Text[..Caret] + Text[(Caret + 1)..];
        return true;
    }

    public bool MoveCaret(int delta)
    {
        int next = Math.Clamp(Caret + delta, 0, Text.Length);
        if (next == Caret) return false;
        Caret = next;
        return true;
    }

    public bool Home() => MoveCaret(-Caret);

    public bool End() => MoveCaret(Text.Length - Caret);

    /// <summary>清空（「添加」之后）。</summary>
    public void Clear()
    {
        Text = "";
        Caret = 0;
    }

    /// <summary>整段替换（不经过逐个按键），光标放到末尾。</summary>
    public void Set(string text)
    {
        Text = Clip(Sanitize(text));
        Caret = Text.Length;
    }

    /// <summary>去控制字符（回车、Tab 等），其余原样：进程名里可以有空格、点、连字符。</summary>
    private static string Sanitize(string s)
    {
        if (s.Length == 0) return s;
        Span<char> buffer = s.Length <= 128 ? stackalloc char[s.Length] : new char[s.Length];
        int n = 0;
        foreach (char c in s)
            if (!char.IsControl(c)) buffer[n++] = c;
        return new string(buffer[..n]);
    }

    private string Clip(string s) => s.Length > MaxLength ? s[..MaxLength] : s;
}
