using GlideShell.Core.Ui;

namespace GlideShell.Tests.Ui;

/// <summary>#7：#7 输入进程名的输入框自己画以后，编辑逻辑单独测。</summary>
public class TextFieldTests
{
    [Fact]
    public void Typing_appends_at_the_caret()
    {
        var f = new TextField();
        Assert.True(f.Insert("n"));
        Assert.True(f.Insert("o"));
        Assert.Equal("no", f.Text);
        Assert.Equal(2, f.Caret);
    }

    [Fact]
    public void Typing_in_the_middle_inserts_where_the_caret_is()
    {
        var f = new TextField("mstsc");
        f.Home();
        f.MoveCaret(3);
        Assert.True(f.Insert("X"));
        Assert.Equal("mstXsc", f.Text);
        Assert.Equal(4, f.Caret);
    }

    [Fact]
    public void Control_characters_are_dropped_but_spaces_kept()
    {
        var f = new TextField();
        Assert.False(f.Insert("\r\n\t"));
        Assert.True(f.Insert("Windows Terminal\r\n"));
        Assert.Equal("Windows Terminal", f.Text);
    }

    [Fact]
    public void Paste_is_clipped_to_the_max_length()
    {
        var f = new TextField(maxLength: 5);
        Assert.True(f.Insert("abcdefgh"));
        Assert.Equal("abcde", f.Text);
        Assert.Equal(5, f.Caret);
        Assert.False(f.Insert("x"));
        Assert.Equal("abcde", f.Text);
    }

    [Fact]
    public void Backspace_and_delete_respect_the_ends()
    {
        var f = new TextField("abc");
        Assert.True(f.Backspace()); // 光标在末尾：删掉最后一个字
        Assert.Equal("ab", f.Text);
        f.Home();
        Assert.False(f.Backspace()); // 最前面没有可删的
        Assert.Equal("ab", f.Text);
        f.End();
        Assert.False(f.DeleteForward()); // 最后面没有可删的
        Assert.Equal("ab", f.Text);
        f.Home();
        Assert.True(f.DeleteForward());
        Assert.Equal("b", f.Text);
        Assert.Equal(0, f.Caret);
    }

    [Fact]
    public void Caret_moves_are_clamped()
    {
        var f = new TextField("abc");
        Assert.True(f.MoveCaret(-10));
        Assert.Equal(0, f.Caret);
        Assert.False(f.MoveCaret(-1));
        Assert.True(f.MoveCaret(99));
        Assert.Equal(3, f.Caret);
        Assert.False(f.MoveCaret(1));
    }

    [Fact]
    public void Home_and_end_jump_to_the_edges()
    {
        var f = new TextField("hello");
        Assert.True(f.Home());
        Assert.Equal(0, f.Caret);
        Assert.True(f.End());
        Assert.Equal(5, f.Caret);
    }

    [Fact]
    public void Clear_empties_the_text_and_puts_the_caret_back()
    {
        var f = new TextField("mstsc");
        f.Home();
        f.Clear();
        Assert.True(f.IsEmpty);
        Assert.Equal(0, f.Caret);
        Assert.True(f.Insert("a"));
        Assert.Equal("a", f.Text);
    }

    [Fact]
    public void Set_replaces_everything_and_puts_the_caret_at_the_end()
    {
        var f = new TextField("old");
        f.Set("ne\r\nw");
        Assert.Equal("new", f.Text);
        Assert.Equal(3, f.Caret);
        f.Set(new string('x', 100));
        Assert.Equal(TextField.DefaultMaxLength, f.Text.Length);
    }

    [Fact]
    public void Constructor_clips_and_strips()
    {
        var f = new TextField("a\tb\rc", maxLength: 2);
        Assert.Equal("ab", f.Text);
        Assert.Equal(2, f.Caret);
    }
}
