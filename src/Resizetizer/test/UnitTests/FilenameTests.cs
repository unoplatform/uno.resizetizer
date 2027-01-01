using System.Runtime.InteropServices;
using Xunit;

namespace Uno.Resizetizer.Tests
{
	public sealed class WindowsTheory : TheoryAttribute
	{
		public WindowsTheory()
			: base()
		{
			if (!RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
			{
				Skip = $"Ignored unless on Windows";
			}
		}
	}

	public sealed class WindowsFact : FactAttribute
	{
		public WindowsFact()
		{
			if (!RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
			{
				Skip = $"Ignored unless on Windows";
			}
		}
	}

	public sealed class UnixTheory : TheoryAttribute
	{
		public UnixTheory()
			: base()
		{
			if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
			{
				Skip = $"Ignored on Windows";
			}
		}
	}

	public class FilenameTests
	{
		[Theory]
		[InlineData("one.png")]
		[InlineData("o1.png")]
		[InlineData("two2.png")]
		[InlineData("t3hree.png")]
		[InlineData("f4our5.png")]
		[InlineData("o_ne.png")]
		[InlineData("o_1.png")]
		[InlineData("t_w_o2.png")]
		[InlineData("t_3_hree.png")]
		[InlineData("f4_our5.png")]
		[InlineData("O1.png")]
		[InlineData("_t3_hree.png")]
		[InlineData("_1one.png")]
		[InlineData("o1_.png")]
		public void ValidFilenames(string filename)
			=> Assert.True(IsValidFilename(filename));

		[WindowsTheory]
		[InlineData("C:\\some\\path\\one.png")]
		[InlineData("C:\\some\\path\\o1.png")]
		[InlineData("C:\\some\\path\\two2.png")]
		[InlineData("C:\\some\\path\\t3hree.png")]
		[InlineData("C:\\some\\path\\f4our5.png")]
		public void ValidFilenames_Windows(string filename)
			=> Assert.True(IsValidFilename(filename));

		[UnixTheory]
		[InlineData("/some/one.png")]
		[InlineData("/some/o1.png")]
		[InlineData("/some/two2.png")]
		[InlineData("/some/t3hree.png")]
		[InlineData("/some/f4our5.png")]
		[InlineData("/some/path_.png")]
		[InlineData("/some/f4oUr5.png")]
		public void ValidFilenames_Unix(string filename)
			=> Assert.True(IsValidFilename(filename));

		[Theory]
		[InlineData("1one.png")]
		[InlineData("t-wo2.png")]
		[InlineData("f4our 5.png")]
		public void InvalidFilenames(string filename)
			=> Assert.False(IsValidFilename(filename));

		[WindowsTheory]
		[InlineData("C:\\some\\path\\on-e.png")]
		[InlineData("C:\\some\\path\\2o1.png")]
		[InlineData("C:\\some\\path\\t3+hree.png")]
		[InlineData("C:\\some\\path\\f4o ur5.png")]
		public void InvalidFilenames_Windows(string filename)
			=> Assert.False(IsValidFilename(filename));

		[UnixTheory]
		[InlineData("/some/3two2.png")]
		[InlineData("/some/t-3hree.png")]
		public void InvalidFilenames_Unix(string filename)
			=> Assert.False(IsValidFilename(filename));

		[Theory]
		[InlineData("a.png")]
		[InlineData("MyIcon.png")]
		[InlineData("_icon.png")]
		[InlineData("icon_.png")]
		[InlineData("_a_.png")]
		[InlineData("Square44x44Logo.png")]
		public void ValidFilenames_LoosenedRules(string filename)
			=> Assert.True(IsValidFilename(filename));

		// The previous pattern ended in `[^_]`, so every character except an underscore was
		// accepted in the last position regardless of the rest of the rule.
		[Theory]
		[InlineData("logo-.png")]
		[InlineData("logo .png")]
		[InlineData("logo..png")]
		[InlineData("logo&.png")]
		[InlineData("café.png")]
		public void InvalidFilenames_TrailingCharacter(string filename)
			=> Assert.False(IsValidFilename(filename));

		[Theory]
		[InlineData("logo.dark.png")]
		[InlineData("my-icon.png")]
		[InlineData("my icon.png")]
		[InlineData("1icon.png")]
		[InlineData("_.png")]
		[InlineData("__.png")]
		public void InvalidFilenames_UnsupportedCharacters(string filename)
			=> Assert.False(IsValidFilename(filename));

		// Java keywords collide with the generated R field ("invalid symbol name" from aapt2);
		// the Win32 device stems cannot be opened as files on Windows.
		[Theory]
		[InlineData("class.png")]
		[InlineData("new.png")]
		[InlineData("Class.png")]
		[InlineData("aux.png")]
		[InlineData("nul.png")]
		[InlineData("com1.png")]
		public void InvalidFilenames_ReservedNames(string filename)
			=> Assert.False(IsValidFilename(filename));

		bool IsValidFilename(string filename)
			=> Utils.IsValidResourceFilename(filename);
	}
}
