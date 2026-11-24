using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Microsoft.Build.Utilities;
using SkiaSharp;
using Xunit;

namespace Uno.Resizetizer.Tests
{
	public class UtilsTests
	{
		[Collection(TargetPlatformCollection.Name)]
		public class GenerateIcoFileTests
		{
			[Fact]
			public void DefaultFreshnessChecksForegroundOnlyIconAndRegeneratesWhenNewer()
			{
				var root = Path.Combine(Path.GetTempPath(), "uno-resizetizer-utilstests-" + Path.GetRandomFileName());
				Directory.CreateDirectory(root);
				try
				{
					var source = Path.Combine(root, "fg.png");
					File.Copy("images/camera_color.png", source);
					var info = ResizeImageInfo.Parse(new TaskItem(source, new Dictionary<string, string>
					{
						["IsAppIcon"] = bool.TrueString,
						["Link"] = "appicon",
					}));
					Assert.Null(info.Filename);
					Assert.Equal(source, info.ForegroundFilename);

					var logger = new TestLogger();
					var generated = Utils.GenerateIcoFile(root, logger, info, "appicon");
					Assert.True(File.Exists(generated.Filename));
					var firstBytes = File.ReadAllBytes(generated.Filename);

					var past = DateTime.UtcNow.AddMinutes(-5);
					File.SetLastWriteTimeUtc(source, past);
					File.SetLastWriteTimeUtc(generated.Filename, past.AddMinutes(1));
					var baseline = File.GetLastWriteTimeUtc(generated.Filename);

					logger = new TestLogger();
					Utils.GenerateIcoFile(root, logger, info, "appicon");
					Assert.Equal(baseline, File.GetLastWriteTimeUtc(generated.Filename));
					Assert.Contains(logger.Messages, m => m.StartsWith("Skipping ", StringComparison.Ordinal));

					// Equal source and destination timestamps must remain up to date.
					File.SetLastWriteTimeUtc(source, baseline);
					Assert.Equal(baseline, File.GetLastWriteTimeUtc(source));
					logger = new TestLogger();
					Utils.GenerateIcoFile(root, logger, info, "appicon");
					Assert.Equal(baseline, File.GetLastWriteTimeUtc(generated.Filename));
					Assert.Contains(logger.Messages, m => m.StartsWith("Skipping ", StringComparison.Ordinal));

					File.Copy("images/camera.png", source, overwrite: true);
					File.SetLastWriteTimeUtc(source, DateTime.UtcNow.AddMinutes(1));
					logger = new TestLogger();
					Utils.GenerateIcoFile(root, logger, info, "appicon");
					Assert.DoesNotContain(logger.Messages, m => m.StartsWith("Skipping ", StringComparison.Ordinal));
					Assert.False(firstBytes.SequenceEqual(File.ReadAllBytes(generated.Filename)));
				}
				finally
				{
					if (Directory.Exists(root))
					{
						Directory.Delete(root, recursive: true);
					}
				}
			}

			[Fact]
			public void DefaultFreshnessChecksDualLayerIconAndEqualTimestampRule()
			{
				var root = Path.Combine(Path.GetTempPath(), "uno-resizetizer-utilstests-" + Path.GetRandomFileName());
				Directory.CreateDirectory(root);
				try
				{
					var background = Path.Combine(root, "bg.png");
					var foreground = Path.Combine(root, "fg.png");
					File.Copy("images/loginbg.png", background);
					File.Copy("images/camera_color.png", foreground);
					var info = ResizeImageInfo.Parse(new TaskItem(background, new Dictionary<string, string>
					{
						["IsAppIcon"] = bool.TrueString,
						["Link"] = "appicon",
						["ForegroundFile"] = foreground,
					}));
					Assert.Equal(background, info.Filename);
					Assert.Equal(foreground, info.ForegroundFilename);

					var logger = new TestLogger();
					var generated = Utils.GenerateIcoFile(root, logger, info, "appicon");
					Assert.True(File.Exists(generated.Filename));

					var past = DateTime.UtcNow.AddMinutes(-10);
					File.SetLastWriteTimeUtc(background, past);
					File.SetLastWriteTimeUtc(foreground, past);
					File.SetLastWriteTimeUtc(generated.Filename, past.AddMinutes(5));
					var baseline = File.GetLastWriteTimeUtc(generated.Filename);

					// Both sources older than destination -> skip.
					logger = new TestLogger();
					Utils.GenerateIcoFile(root, logger, info, "appicon");
					Assert.Equal(baseline, File.GetLastWriteTimeUtc(generated.Filename));
					Assert.Contains(logger.Messages, m => m.StartsWith("Skipping ", StringComparison.Ordinal));

					// Equal timestamps on both sources must still skip.
					File.SetLastWriteTimeUtc(background, baseline);
					File.SetLastWriteTimeUtc(foreground, baseline);
					Assert.Equal(baseline, File.GetLastWriteTimeUtc(background));
					Assert.Equal(baseline, File.GetLastWriteTimeUtc(foreground));
					logger = new TestLogger();
					Utils.GenerateIcoFile(root, logger, info, "appicon");
					Assert.Equal(baseline, File.GetLastWriteTimeUtc(generated.Filename));
					Assert.Contains(logger.Messages, m => m.StartsWith("Skipping ", StringComparison.Ordinal));

					// Newer foreground alone must regenerate even when background stays older.
					File.SetLastWriteTimeUtc(background, past);
					File.SetLastWriteTimeUtc(foreground, DateTime.UtcNow.AddMinutes(1));
					logger = new TestLogger();
					Utils.GenerateIcoFile(root, logger, info, "appicon");
					var afterForegroundTime = File.GetLastWriteTimeUtc(generated.Filename);
					Assert.True(afterForegroundTime > baseline);
					Assert.DoesNotContain(logger.Messages, m => m.StartsWith("Skipping ", StringComparison.Ordinal));

					// Newer background alone must regenerate even when foreground stays older.
					File.SetLastWriteTimeUtc(foreground, past);
					File.SetLastWriteTimeUtc(generated.Filename, past.AddMinutes(5));
					baseline = File.GetLastWriteTimeUtc(generated.Filename);
					File.SetLastWriteTimeUtc(background, DateTime.UtcNow.AddMinutes(1));
					logger = new TestLogger();
					Utils.GenerateIcoFile(root, logger, info, "appicon");
					Assert.True(File.GetLastWriteTimeUtc(generated.Filename) > baseline);
					Assert.DoesNotContain(logger.Messages, m => m.StartsWith("Skipping ", StringComparison.Ordinal));

					// Missing declared layer with other layer and cached ICO present must not skip (!sourceExists).
					File.SetLastWriteTimeUtc(background, past);
					File.SetLastWriteTimeUtc(generated.Filename, past.AddMinutes(5));
					baseline = File.GetLastWriteTimeUtc(generated.Filename);
					File.Delete(foreground);
					logger = new TestLogger();
					Utils.GenerateIcoFile(root, logger, info, "appicon");
					Assert.True(File.GetLastWriteTimeUtc(generated.Filename) > baseline);
					Assert.DoesNotContain(logger.Messages, m => m.StartsWith("Skipping ", StringComparison.Ordinal));
				}
				finally
				{
					if (Directory.Exists(root))
					{
						Directory.Delete(root, recursive: true);
					}
				}
			}
		}

		public class ParseColorString
		{
			[Theory]
			[InlineData("#abcdef", 0xffabcdef)]
			[InlineData("#12345678", 0x12345678)]
			[InlineData("12345678", 0x12345678)]
			public void ParsesHexValues(string hex, uint argb)
			{
				var parsed = Utils.ParseColorString(hex);

				Assert.NotNull(parsed);
				Assert.Equal(argb, parsed.Value);
			}

			[Theory]
			[InlineData("Red", 0xFFFF0000)]
			[InlineData("Green", 0xFF008000)]
			[InlineData("Blue", 0xFF0000FF)]
			[InlineData("Grey", 0xFF808080)]
			[InlineData("Gray", 0xFF808080)]
			[InlineData("LightSlateGrey", 0xFF778899)]
			[InlineData("LightSlateGray", 0xFF778899)]
			public void ParsesNamedColors(string name, uint argb)
			{
				var parsed = Utils.ParseColorString(name);

				Assert.NotNull(parsed);
				Assert.Equal(argb, parsed.Value);
			}
		}

		public class ParseSizeString
		{
			[Theory]
			[InlineData("1,2")]
			[InlineData("1;2")]
			public void ParsesHexValues(string hex)
			{
				var parsed = Utils.ParseSizeString(hex);

				Assert.NotNull(parsed);
				Assert.Equal(new SKSize(1, 2), parsed);
			}

			[Theory]
			[InlineData(null)]
			[InlineData("")]
			public void SupportsEmptyNull(string hex)
			{
				var parsed = Utils.ParseSizeString(hex);

				Assert.Null(parsed);
			}
		}
	}
}
