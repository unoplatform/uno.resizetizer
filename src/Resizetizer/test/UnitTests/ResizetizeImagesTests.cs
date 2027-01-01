using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using Microsoft.Build.Framework;
using Microsoft.Build.Utilities;
using SkiaSharp;
using Xunit;

namespace Uno.Resizetizer.Tests
{
	public class ResizetizeImagesTests
	{
		public abstract class ExecuteForApp : MSBuildTaskTestFixture<ResizetizeImages_v0>
		{
			protected static readonly Dictionary<string, string> ResizeMetadata = new() { ["Resize"] = "true" };

			protected ResizetizeImages_v0 GetNewTask(string type, params ITaskItem[] items) =>
				new ResizetizeImages_v0
				{
					TargetFramework = type ?? string.Empty,
					PlatformType = type,
					IntermediateOutputPath = DestinationDirectory,
					IntermediateOutputIconPath = DestinationDirectory,
					InputsFile = new string[] {"unoimage.inputs" },
					Images = items,
					BuildEngine = this,
				};

			protected ITaskItem GetCopiedResource(ResizetizeImages_v0 task, string path) =>
				task.CopiedResources.Single(c => c.ItemSpec.Replace('\\', '/').EndsWith(path, StringComparison.Ordinal));
		}

		[Collection(TargetPlatformCollection.Name)]
		public class ExecuteForAndroid : ExecuteForApp
		{
			ResizetizeImages_v0 GetNewTask(params ITaskItem[] items) =>
				GetNewTask("android", items);

			// https://github.com/unoplatform/uno.resizetizer/issues/409
			// The up-to-date check used to look for the output under the source's extension, a file a vector
			// icon never produces, so every size was rasterized again on every run
			[Theory]
			[InlineData("appiconfg.svg")]
			[InlineData("camera.png")]
			public void UpToDateAppIconsAreSkipped(string icon)
			{
				var inputsFile = WriteInputsFile();
				ITaskItem[] GetItems() => new[]
				{
					new TaskItem($"images/{icon}", new Dictionary<string, string>
					{
						["IsAppIcon"] = bool.TrueString,
					}),
				};

				var first = GetNewTask(GetItems());
				first.InputsFile = inputsFile;
				Assert.True(first.Execute(), LogErrorEvents.FirstOrDefault()?.Message);
				Assert.Contains(LogMessageEvents, m => m.Message.StartsWith(AppIconRendered, StringComparison.Ordinal));

				LogMessageEvents.Clear();

				var second = GetNewTask(GetItems());
				second.InputsFile = inputsFile;
				Assert.True(second.Execute(), LogErrorEvents.FirstOrDefault()?.Message);

				Assert.DoesNotContain(LogMessageEvents, m => m.Message.StartsWith(AppIconRendered, StringComparison.Ordinal));
			}

			[Theory]
			// The icon is drawn from the background, the foreground and the metadata in the inputs file
			[InlineData("background")]
			[InlineData("foreground")]
			[InlineData("inputs")]
			public void ChangedAppIconInputsAreRegenerated(string changed)
			{
				var inputsFile = WriteInputsFile();
				var background = Path.Combine(DestinationDirectory, "icon.png");
				var foreground = Path.Combine(DestinationDirectory, "icon_foreground.png");
				File.Copy("images/camera.png", background);
				File.Copy("images/camera.png", foreground);

				ITaskItem[] GetItems() => new[]
				{
					new TaskItem(background, new Dictionary<string, string>
					{
						["IsAppIcon"] = bool.TrueString,
						["ForegroundFile"] = foreground,
					}),
				};

				var first = GetNewTask(GetItems());
				first.InputsFile = inputsFile;
				Assert.True(first.Execute(), LogErrorEvents.FirstOrDefault()?.Message);

				LogMessageEvents.Clear();

				var touched = changed switch
				{
					"background" => background,
					"foreground" => foreground,
					_ => inputsFile[0],
				};
				File.SetLastWriteTimeUtc(touched, DateTime.UtcNow.AddMinutes(1));

				var second = GetNewTask(GetItems());
				second.InputsFile = inputsFile;
				Assert.True(second.Execute(), LogErrorEvents.FirstOrDefault()?.Message);

				Assert.Contains(LogMessageEvents, m => m.Message.StartsWith(AppIconRendered, StringComparison.Ordinal));
			}

			// Logged by SkiaSharpAppIconTools for each size it rasterizes, so its absence means the size was skipped
			const string AppIconRendered = "Save app icon took";

			string[] WriteInputsFile()
			{
				Directory.CreateDirectory(DestinationDirectory);

				var inputsFile = Path.Combine(DestinationDirectory, "unoimage.inputs");
				File.WriteAllText(inputsFile, string.Empty);
				return new[] { inputsFile, inputsFile };
			}

			[Fact]
			public void NoItemsSucceed()
			{
				var task = GetNewTask();

				var success = task.Execute();

				Assert.True(success, LogErrorEvents.FirstOrDefault()?.Message);
			}

			[Fact]
			public void NullItemsSucceed()
			{
				var task = GetNewTask(null);

				var success = task.Execute();

				Assert.True(success, LogErrorEvents.FirstOrDefault()?.Message);
			}

			[Fact]
			public void NonExistantFileFails()
			{
				var items = new[]
				{
					new TaskItem("non-existant.png"),
				};

				var task = GetNewTask(items);

				var success = task.Execute();

				Assert.False(success);
			}

			[Fact]
			public void ValidFileSucceeds()
			{
				var items = new[]
				{
					new TaskItem("images/camera.png"),
				};

				var task = GetNewTask(items);

				var success = task.Execute();

				Assert.True(success, LogErrorEvents.FirstOrDefault()?.Message);
			}

			[Fact]
			public void ValidVectorFileSucceeds()
			{
				var items = new[]
				{
					new TaskItem("images/camera.svg"),
				};

				var task = GetNewTask(items);

				var success = task.Execute();

				Assert.True(success, LogErrorEvents.FirstOrDefault()?.Message);
			}

			[Theory]
			[InlineData("camera", null, "camera")]
			[InlineData("camera", "", "camera")]
			[InlineData("camera", "camera", "camera")]
			[InlineData("camera", "camera.png", "camera")]
			//[InlineData("camera", "folder/camera.png", "camera")]
			[InlineData("camera", "the_alias", "the_alias")]
			[InlineData("camera", "the_alias.png", "the_alias")]
			//[InlineData("camera", "folder/the_alias.png", "the_alias")]
			[InlineData("camera_color", null, "camera_color")]
			[InlineData("camera_color", "", "camera_color")]
			[InlineData("camera_color", "camera_color", "camera_color")]
			[InlineData("camera_color", "camera_color.png", "camera_color")]
			//[InlineData("camera_color", "folder/camera_color.png", "camera_color")]
			[InlineData("camera_color", "the_alias", "the_alias")]
			[InlineData("camera_color", "the_alias.png", "the_alias")]
			//[InlineData("camera_color", "folder/the_alias.png", "the_alias")]
			public void SingleRasterAppIconWithOnlyPathSucceedsWithoutVectors(string name, string alias, string outputName)
			{
				var items = new[]
				{
					new TaskItem($"images/{name}.png", new Dictionary<string, string>
					{
						["IsAppIcon"] = bool.TrueString,
						["Link"] = alias,
					}),
				};

				var task = GetNewTask(items);
				var success = task.Execute();
				Assert.True(success, LogErrorEvents.FirstOrDefault()?.Message);

				AssertFileSize($"mipmap-mdpi/{outputName}.png", 48, 48);
				AssertFileSize($"mipmap-mdpi/{outputName}_background.png", 108, 108);
				AssertFileSize($"mipmap-mdpi/{outputName}_foreground.png", 108, 108);

				AssertFileSize($"mipmap-xhdpi/{outputName}.png", 96, 96);
				AssertFileSize($"mipmap-xhdpi/{outputName}_background.png", 216, 216);
				AssertFileSize($"mipmap-xhdpi/{outputName}_foreground.png", 216, 216);

				AssertFileExists($"mipmap-anydpi-v26/{outputName}.xml");
				AssertFileExists($"mipmap-anydpi-v26/{outputName}_round.xml");

				AssertFileContains($"mipmap-anydpi-v26/{outputName}.xml",
					$"<foreground android:drawable=\"@mipmap/{outputName}_foreground\"/>",
					$"<background android:drawable=\"@mipmap/{outputName}_background\"/>");

				AssertFileContains($"mipmap-anydpi-v26/{outputName}_round.xml",
					$"<foreground android:drawable=\"@mipmap/{outputName}_foreground\"/>",
					$"<background android:drawable=\"@mipmap/{outputName}_background\"/>");

				AssertFileMatches($"mipmap-mdpi/{outputName}.png", new object[] { name, alias, "m", "i" });
				AssertFileMatches($"mipmap-mdpi/{outputName}_background.png", new object[] { name, alias, "m", "b" });
				AssertFileMatches($"mipmap-mdpi/{outputName}_foreground.png", new object[] { name, alias, "m", "f" });
				AssertFileMatches($"mipmap-xhdpi/{outputName}.png", new object[] { name, alias, "xh", "i" });
				AssertFileMatches($"mipmap-xhdpi/{outputName}_background.png", new object[] { name, alias, "xh", "b" });
				AssertFileMatches($"mipmap-xhdpi/{outputName}_foreground.png", new object[] { name, alias, "xh", "f" });
			}

			// The adaptive icon xml and the mipmap bitmaps have to resolve to one resource:
			// the xml used to be lowercased while the bitmaps kept the author's casing.
			[Theory]
			[InlineData("MixedCase.png", "mixedcase")]
			[InlineData("UPPER.png", "upper")]
			public void AppIconNameIsLowercasedConsistently(string alias, string outputName)
			{
				var items = new[]
				{
					new TaskItem("images/camera.png", new Dictionary<string, string>
					{
						["IsAppIcon"] = bool.TrueString,
						["Link"] = alias,
					}),
				};

				var task = GetNewTask(items);
				var success = task.Execute();
				Assert.True(success, LogErrorEvents.FirstOrDefault()?.Message);

				AssertFileExists($"mipmap-mdpi/{outputName}.png");
				AssertFileExists($"mipmap-mdpi/{outputName}_background.png");
				AssertFileExists($"mipmap-mdpi/{outputName}_foreground.png");
				AssertFileExists($"mipmap-anydpi-v26/{outputName}.xml");

				AssertFileContains($"mipmap-anydpi-v26/{outputName}.xml",
					$"<foreground android:drawable=\"@mipmap/{outputName}_foreground\"/>",
					$"<background android:drawable=\"@mipmap/{outputName}_background\"/>");
			}

			// https://github.com/unoplatform/uno.resizetizer/issues/293
			// A vector app icon is rasterized again on every run (https://github.com/unoplatform/uno.resizetizer/issues/409),
			// so the PNGs it produces must not be rewritten when they come out the same
			[Fact]
			public void UnchangedAppIconsAreNotRewritten()
			{
				ITaskItem[] GetItems(string tintColor) => new[]
				{
					new TaskItem("images/appiconfg.svg", new Dictionary<string, string>
					{
						["IsAppIcon"] = bool.TrueString,
						["TintColor"] = tintColor,
					}),
				};

				Assert.True(GetNewTask(GetItems("#0000FF")).Execute(), LogErrorEvents.FirstOrDefault()?.Message);

				var icons = Directory.GetFiles(DestinationDirectory, "*.png", SearchOption.AllDirectories);
				Assert.NotEmpty(icons);
				var past = new DateTime(2020, 1, 1, 0, 0, 0, DateTimeKind.Utc);
				foreach (var icon in icons)
				{
					File.SetLastWriteTimeUtc(icon, past);
				}

				Assert.True(GetNewTask(GetItems("#0000FF")).Execute(), LogErrorEvents.FirstOrDefault()?.Message);

				Assert.All(icons, icon => Assert.Equal(past, File.GetLastWriteTimeUtc(icon)));

				Assert.True(GetNewTask(GetItems("#FF0000")).Execute(), LogErrorEvents.FirstOrDefault()?.Message);

				// TintColor recolors the foreground layer
				var foreground = icons.Where(icon => icon.EndsWith("_foreground.png", StringComparison.Ordinal)).ToArray();
				Assert.NotEmpty(foreground);
				Assert.All(foreground, icon => Assert.NotEqual(past, File.GetLastWriteTimeUtc(icon)));
			}

			//[Theory(Skip = "App icon for android is in WIP mode")]
			[Theory]
			[InlineData("appicon", null, "appicon")]
			[InlineData("appicon", "", "appicon")]
			[InlineData("appicon", "appicon", "appicon")]
			[InlineData("appicon", "appicon.png", "appicon")]
			//[InlineData("appicon", "folder/appicon.png", "appicon")]
			[InlineData("appicon", "the_alias", "the_alias")]
			[InlineData("appicon", "the_alias.png", "the_alias")]
			//[InlineData("appicon", "folder/the_alias.png", "the_alias")]
			[InlineData("camera", null, "camera")]
			[InlineData("camera", "", "camera")]
			[InlineData("camera", "camera", "camera")]
			[InlineData("camera", "camera.png", "camera")]
			//[InlineData("camera", "folder/camera.png", "camera")]
			[InlineData("camera", "the_alias", "the_alias")]
			[InlineData("camera", "the_alias.png", "the_alias")]
			//[InlineData("camera", "folder/the_alias.png", "the_alias")]
			public void SingleVectorAppIconWithOnlyPathSucceedsWithoutVectors(string name, string alias, string outputName)
			{
				var items = new[]
				{
					new TaskItem($"images/{name}.svg", new Dictionary<string, string>
					{
						["IsAppIcon"] = bool.TrueString,
						["Link"] = alias,
					}),
				};

				var task = GetNewTask(items);
				var success = task.Execute();
				Assert.True(success, LogErrorEvents.FirstOrDefault()?.Message);

				AssertFileSize($"mipmap-mdpi/{outputName}.png", 48, 48);
				AssertFileSize($"mipmap-mdpi/{outputName}_background.png", 108, 108);
				AssertFileSize($"mipmap-mdpi/{outputName}_foreground.png", 108, 108);

				AssertFileSize($"mipmap-xhdpi/{outputName}.png", 96, 96);
				AssertFileSize($"mipmap-xhdpi/{outputName}_background.png", 216, 216);
				AssertFileSize($"mipmap-xhdpi/{outputName}_foreground.png", 216, 216);

				AssertFileExists($"mipmap-anydpi-v26/{outputName}.xml");
				AssertFileExists($"mipmap-anydpi-v26/{outputName}_round.xml");

				AssertFileContains($"mipmap-anydpi-v26/{outputName}.xml",
					$"<foreground android:drawable=\"@mipmap/{outputName}_foreground\"/>",
					$"<background android:drawable=\"@mipmap/{outputName}_background\"/>");

				AssertFileContains($"mipmap-anydpi-v26/{outputName}_round.xml",
					$"<foreground android:drawable=\"@mipmap/{outputName}_foreground\"/>",
					$"<background android:drawable=\"@mipmap/{outputName}_background\"/>");

				AssertFileMatches($"mipmap-mdpi/{outputName}.png", new object[] { name, alias, "m", "i" });
				AssertFileMatches($"mipmap-mdpi/{outputName}_background.png", new object[] { name, alias, "m", "b" });
				AssertFileMatches($"mipmap-mdpi/{outputName}_foreground.png", new object[] { name, alias, "m", "f" });
				AssertFileMatches($"mipmap-xhdpi/{outputName}.png", new object[] { name, alias, "xh", "i" });
				AssertFileMatches($"mipmap-xhdpi/{outputName}_background.png", new object[] { name, alias, "xh", "b" });
				AssertFileMatches($"mipmap-xhdpi/{outputName}_foreground.png", new object[] { name, alias, "xh", "f" });
			}

			[Theory]
			[InlineData("appicon", null, "dotnet_background")]
			[InlineData("appicon", "", "dotnet_background")]
			[InlineData("appicon", "appicon", "appicon")]
			[InlineData("appicon", "appicon.png", "appicon")]
			//[InlineData("appicon", "folder/appicon.png", "appicon")]
			[InlineData("appicon", "the_alias", "the_alias")]
			[InlineData("appicon", "the_alias.png", "the_alias")]
			//[InlineData("appicon", "folder/the_alias.png", "the_alias")]
			[InlineData("camera", null, "dotnet_background")]
			[InlineData("camera", "", "dotnet_background")]
			[InlineData("camera", "camera", "camera")]
			[InlineData("camera", "camera.png", "camera")]
			//[InlineData("camera", "folder/camera.png", "camera")]
			[InlineData("camera", "the_alias", "the_alias")]
			[InlineData("camera", "the_alias.png", "the_alias")]
			//[InlineData("camera", "folder/the_alias.png", "the_alias")]
			[InlineData("prismicon", "rasters", "rasters")]
			public void MultipleVectorAppIconWithOnlyPathConvertsToRaster(string name, string alias, string outputName)
			{
				var items = new[]
				{
					new TaskItem("images/dotnet_background.svg", new Dictionary<string, string>
					{
						["IsAppIcon"] = bool.TrueString,
						["ForegroundFile"] = $"images/{name}.svg",
						["Link"] = alias,
					}),
				};

				var task = GetNewTask(items);
				var success = task.Execute();
				Assert.True(success, LogErrorEvents.FirstOrDefault()?.Message);

				AssertFileSize($"mipmap-mdpi/{outputName}.png", 48, 48);
				AssertFileSize($"mipmap-mdpi/{outputName}_background.png", 108, 108);
				AssertFileSize($"mipmap-mdpi/{outputName}_foreground.png", 108, 108);

				AssertFileSize($"mipmap-xhdpi/{outputName}.png", 96, 96);
				AssertFileSize($"mipmap-xhdpi/{outputName}_background.png", 216, 216);
				AssertFileSize($"mipmap-xhdpi/{outputName}_foreground.png", 216, 216);

				AssertFileExists($"mipmap-anydpi-v26/{outputName}.xml");
				AssertFileExists($"mipmap-anydpi-v26/{outputName}_round.xml");

				AssertFileContains($"mipmap-anydpi-v26/{outputName}.xml",
					$"<foreground android:drawable=\"@mipmap/{outputName}_foreground\"/>",
					$"<background android:drawable=\"@mipmap/{outputName}_background\"/>");

				AssertFileContains($"mipmap-anydpi-v26/{outputName}_round.xml",
					$"<foreground android:drawable=\"@mipmap/{outputName}_foreground\"/>",
					$"<background android:drawable=\"@mipmap/{outputName}_background\"/>");

				AssertFileMatches($"mipmap-mdpi/{outputName}.png", new object[] { name, alias, "m", "i" });
				AssertFileMatches($"mipmap-mdpi/{outputName}_background.png", new object[] { name, alias, "m", "b" });
				AssertFileMatches($"mipmap-mdpi/{outputName}_foreground.png", new object[] { name, alias, "m", "f" });

				AssertFileMatches($"mipmap-xhdpi/{outputName}.png", new object[] { name, alias, "xh", "i" });
				AssertFileMatches($"mipmap-xhdpi/{outputName}_background.png", new object[] { name, alias, "xh", "b" });
				AssertFileMatches($"mipmap-xhdpi/{outputName}_foreground.png", new object[] { name, alias, "xh", "f" });
			}

			[Theory]
			[InlineData("camera.png", "#00FF00", "#00FF00")]
			[InlineData("camera.png", "#00FF00", "#FFFFFF")]
			[InlineData("camera.png", "#00FF00", null)]
			[InlineData("camera.png", "#FFFFFF", "#00FF00")]
			[InlineData("camera.png", "#FFFFFF", "#FFFFFF")]
			[InlineData("camera.png", "#FFFFFF", null)]
			[InlineData("camera.png", null, "#00FF00")]
			[InlineData("camera.png", null, "#FFFFFF")]
			[InlineData("camera.png", null, null)]
			[InlineData("camera.svg", "#00FF00", "#00FF00")]
			[InlineData("camera.svg", "#00FF00", "#FFFFFF")]
			[InlineData("camera.svg", "#00FF00", null)]
			[InlineData("camera.svg", "#FFFFFF", "#00FF00")]
			[InlineData("camera.svg", "#FFFFFF", "#FFFFFF")]
			[InlineData("camera.svg", "#FFFFFF", null)]
			[InlineData("camera.svg", null, "#00FF00")]
			[InlineData("camera.svg", null, "#FFFFFF")]
			[InlineData("camera.svg", null, null)]
			public void SingleAppIconWithColors(string filename, string colorString, string tintColorString)
			{
				var items = new[]
				{
					new TaskItem($"images/{filename}", new Dictionary<string, string>
					{
						["IsAppIcon"] = bool.TrueString,
						["Color"] = colorString,
						["TintColor"] = tintColorString,
					}),
				};

				var task = GetNewTask(items);
				var success = task.Execute();
				Assert.True(success, LogErrorEvents.FirstOrDefault()?.Message);

				var fn = filename.Replace("camera.", "", StringComparison.OrdinalIgnoreCase);
				AssertFileMatches($"mipmap-mdpi/camera.png", new object[] { fn, colorString, tintColorString, "m", "i" });
				AssertFileMatches($"mipmap-mdpi/camera_background.png", new object[] { fn, colorString, tintColorString, "m", "b" });
				AssertFileMatches($"mipmap-mdpi/camera_foreground.png", new object[] { fn, colorString, tintColorString, "m", "f" });
			}

			[Theory(Skip = "App icon for android is in WIP mode")]
			[InlineData("camera.png", "#00FF00", "#00FF00")]
			[InlineData("camera.png", "#00FF00", "#FFFFFF")]
			[InlineData("camera.png", "#00FF00", null)]
			[InlineData("camera.png", "#FFFFFF", "#00FF00")]
			[InlineData("camera.png", "#FFFFFF", "#FFFFFF")]
			[InlineData("camera.png", "#FFFFFF", null)]
			[InlineData("camera.png", null, "#00FF00")]
			[InlineData("camera.png", null, "#FFFFFF")]
			[InlineData("camera.png", null, null)]
			[InlineData("camera.svg", "#00FF00", "#00FF00")]
			[InlineData("camera.svg", "#00FF00", "#FFFFFF")]
			[InlineData("camera.svg", "#00FF00", null)]
			[InlineData("camera.svg", "#FFFFFF", "#00FF00")]
			[InlineData("camera.svg", "#FFFFFF", "#FFFFFF")]
			[InlineData("camera.svg", "#FFFFFF", null)]
			[InlineData("camera.svg", null, "#00FF00")]
			[InlineData("camera.svg", null, "#FFFFFF")]
			[InlineData("camera.svg", null, null)]
			public void SingleAppIconGeneratesCorrectFilesWithForegroundScale(string filename, string colorString, string tintColorString)
			{
				var items = new[]
				{
					new TaskItem($"images/{filename}", new Dictionary<string, string>
					{
						["IsAppIcon"] = bool.TrueString,
						["Color"] = colorString,
						["TintColor"] = tintColorString,
						["ForegroundScale"] = "0.5",
					}),
				};

				var task = GetNewTask(items);
				var success = task.Execute();
				Assert.True(success, LogErrorEvents.FirstOrDefault()?.Message);

				var fn = filename.Replace("camera.", "", StringComparison.OrdinalIgnoreCase);
				AssertFileMatches($"mipmap-mdpi/camera.png", [fn, colorString, tintColorString, "m", "i"]);
				AssertFileMatches($"mipmap-mdpi/camera_background.png", [fn, colorString, tintColorString, "m", "b"]);
				AssertFileMatches($"mipmap-mdpi/camera_foreground.png", [fn, colorString, tintColorString, "m", "f"]);
			}

			[Theory]
			[InlineData("camera.png", "#00FF00", "#00FF00")]
			[InlineData("camera.png", "#00FF00", "#FFFFFF")]
			[InlineData("camera.png", "#00FF00", null)]
			[InlineData("camera.png", "#FFFFFF", "#00FF00")]
			[InlineData("camera.png", "#FFFFFF", "#FFFFFF")]
			[InlineData("camera.png", "#FFFFFF", null)]
			[InlineData("camera.png", null, "#00FF00")]
			[InlineData("camera.png", null, "#FFFFFF")]
			[InlineData("camera.png", null, null)]
			[InlineData("camera.svg", "#00FF00", "#00FF00")]
			[InlineData("camera.svg", "#00FF00", "#FFFFFF")]
			[InlineData("camera.svg", "#00FF00", null)]
			[InlineData("camera.svg", "#FFFFFF", "#00FF00")]
			[InlineData("camera.svg", "#FFFFFF", "#FFFFFF")]
			[InlineData("camera.svg", "#FFFFFF", null)]
			[InlineData("camera.svg", null, "#00FF00")]
			[InlineData("camera.svg", null, "#FFFFFF")]
			[InlineData("camera.svg", null, null)]
			public void MultipleAppIconWithColors(string filename, string colorString, string tintColorString)
			{
				var items = new[]
				{
					new TaskItem($"images/dotnet_background.svg", new Dictionary<string, string>
					{
						["ForegroundFile"] = $"images/{filename}",
						["IsAppIcon"] = bool.TrueString,
						["Color"] = colorString,
						["TintColor"] = tintColorString,
					}),
				};

				var task = GetNewTask(items);
				var success = task.Execute();
				Assert.True(success, LogErrorEvents.FirstOrDefault()?.Message);

				var fn = filename.Replace("camera.", "", StringComparison.OrdinalIgnoreCase);
				AssertFileMatches($"mipmap-mdpi/dotnet_background.png", new object[] { fn, colorString, tintColorString, "m", "i" });
				AssertFileMatches($"mipmap-mdpi/dotnet_background_background.png", new object[] { fn, colorString, tintColorString, "m", "b" });
				AssertFileMatches($"mipmap-mdpi/dotnet_background_foreground.png", new object[] { fn, colorString, tintColorString, "m", "f" });
			}

			[Theory(Skip = "App icon for android is in WIP mode")]
			[InlineData("camera.png", "#00FF00", "#00FF00")]
			[InlineData("camera.png", "#00FF00", "#FFFFFF")]
			[InlineData("camera.png", "#00FF00", null)]
			[InlineData("camera.png", "#FFFFFF", "#00FF00")]
			[InlineData("camera.png", "#FFFFFF", "#FFFFFF")]
			[InlineData("camera.png", "#FFFFFF", null)]
			[InlineData("camera.png", null, "#00FF00")]
			[InlineData("camera.png", null, "#FFFFFF")]
			[InlineData("camera.png", null, null)]
			[InlineData("camera.svg", "#00FF00", "#00FF00")]
			[InlineData("camera.svg", "#00FF00", "#FFFFFF")]
			[InlineData("camera.svg", "#00FF00", null)]
			[InlineData("camera.svg", "#FFFFFF", "#00FF00")]
			[InlineData("camera.svg", "#FFFFFF", "#FFFFFF")]
			[InlineData("camera.svg", "#FFFFFF", null)]
			[InlineData("camera.svg", null, "#00FF00")]
			[InlineData("camera.svg", null, "#FFFFFF")]
			[InlineData("camera.svg", null, null)]
			public void MultipleAppIconGeneratesCorrectFilesWithForegroundScale(string filename, string colorString, string tintColorString)
			{
				var items = new[]
				{
					new TaskItem($"images/dotnet_background.svg", new Dictionary<string, string>
					{
						["ForegroundFile"] = $"images/{filename}",
						["IsAppIcon"] = bool.TrueString,
						["Color"] = colorString,
						["TintColor"] = tintColorString,
						["ForegroundScale"] = "0.5",
					}),
				};

				var task = GetNewTask(items);
				var success = task.Execute();
				Assert.True(success, LogErrorEvents.FirstOrDefault()?.Message);

				var fn = filename.Replace("camera.", "", StringComparison.OrdinalIgnoreCase);
				AssertFileMatches($"mipmap-mdpi/dotnet_background.png", new object[] { fn, colorString, tintColorString, "m", "i" });
				AssertFileMatches($"mipmap-mdpi/dotnet_background_background.png", new object[] { fn, colorString, tintColorString, "m", "b" });
				AssertFileMatches($"mipmap-mdpi/dotnet_background_foreground.png", new object[] { fn, colorString, tintColorString, "m", "f" });
			}

			[Theory(Skip = "App icon for android is in WIP mode")]
			[InlineData(1, "dotnet_background.svg", "tall_image.png")]
			[InlineData(1, "dotnet_background.svg", "wide_image.png")]
			[InlineData(1, "tall_image.png", "camera.svg")]
			[InlineData(1, "wide_image.png", "camera.svg")]
			[InlineData(0.5, "dotnet_background.svg", "tall_image.png")]
			[InlineData(0.5, "dotnet_background.svg", "wide_image.png")]
			[InlineData(0.5, "tall_image.png", "camera.svg")]
			[InlineData(0.5, "wide_image.png", "camera.svg")]
			public void DiffPropoprtionAppIconWithoutBaseUseBackgroundSize(double fgScale, string bg, string fg)
			{
				var items = new[]
				{
					new TaskItem($"images/{bg}", new Dictionary<string, string>
					{
						["ForegroundFile"] = $"images/{fg}",
						["IsAppIcon"] = bool.TrueString,
						["ForegroundScale"] = fgScale.ToString(CultureInfo.InvariantCulture),
					}),
				};

				var task = GetNewTask(items);
				var success = task.Execute();
				Assert.True(success, LogErrorEvents.FirstOrDefault()?.Message);

				AssertFileSize($"mipmap-mdpi/{Path.GetFileNameWithoutExtension(bg)}_background.png", 108, 108);
				AssertFileSize($"mipmap-mdpi/{Path.GetFileNameWithoutExtension(bg)}_foreground.png", 108, 108);

				AssertFileSize($"mipmap-xhdpi/{Path.GetFileNameWithoutExtension(bg)}_background.png", 216, 216);
				AssertFileSize($"mipmap-xhdpi/{Path.GetFileNameWithoutExtension(bg)}_foreground.png", 216, 216);

				AssertFileMatches($"mipmap-mdpi/{Path.GetFileNameWithoutExtension(bg)}.png", new object[] { fgScale, bg, fg, "m", "i" });
				AssertFileMatches($"mipmap-mdpi/{Path.GetFileNameWithoutExtension(bg)}_background.png", new object[] { fgScale, bg, fg, "m", "b" });
				AssertFileMatches($"mipmap-mdpi/{Path.GetFileNameWithoutExtension(bg)}_foreground.png", new object[] { fgScale, bg, fg, "m", "f" });

				AssertFileMatches($"mipmap-xhdpi/{Path.GetFileNameWithoutExtension(bg)}.png", new object[] { fgScale, bg, fg, "xh", "i" });
				AssertFileMatches($"mipmap-xhdpi/{Path.GetFileNameWithoutExtension(bg)}_background.png", new object[] { fgScale, bg, fg, "xh", "b" });
				AssertFileMatches($"mipmap-xhdpi/{Path.GetFileNameWithoutExtension(bg)}_foreground.png", new object[] { fgScale, bg, fg, "xh", "f" });
			}

			#region Commented by MAUI
			//[Theory]
			//[InlineData(1, 1, "dotnet_background.svg", "tall_image.png", 300, 300)]
			//[InlineData(1, 1, "dotnet_background.svg", "wide_image.png", 300, 300)]
			//[InlineData(0.5, 1, "dotnet_background.svg", "tall_image.png", 150, 150)]
			//[InlineData(0.5, 1, "dotnet_background.svg", "wide_image.png", 150, 150)]
			//[InlineData(1, 0.5, "dotnet_background.svg", "tall_image.png", 300, 300)]
			//[InlineData(1, 0.5, "dotnet_background.svg", "wide_image.png", 300, 300)]
			//[InlineData(1, 1, "tall_image.png", "camera.svg", 300, 300)]
			//[InlineData(0.5, 1, "tall_image.png", "camera.svg", 150, 150)]
			//[InlineData(1, 0.5, "tall_image.png", "camera.svg", 300, 300)]
			//[InlineData(1, 1, "wide_image.png", "camera.svg", 300, 300)]
			//[InlineData(0.5, 1, "wide_image.png", "camera.svg", 150, 150)]
			//[InlineData(1, 0.5, "wide_image.png", "camera.svg", 300, 300)]
			//public void DiffPropoprtionWithBaseSize(double dpi, double fgScale, string bg, string fg, int exWidth, int exHeight)
			//{
			//	var info = new ResizeImageInfo
			//	{
			//		Filename = "images/" + bg,
			//		ForegroundFilename = "images/" + fg,
			//		ForegroundScale = fgScale,
			//		IsAppIcon = true,
			//		Color = SKColors.Orange,
			//		BaseSize = new SKSize(300, 300),
			//	};

			//	var tools = new SkiaSharpAppIconTools(info, Logger);
			//	var dpiPath = new DpiPath("", (decimal)dpi);

			//	tools.Resize(dpiPath, DestinationFilename);

			//	AssertFileSize(DestinationFilename, exWidth, exHeight);
			//}

			//[Theory]
			//[InlineData(1, 1, "dotnet_background.svg", "tall_image.png", 300, 300)]
			//[InlineData(1, 1, "dotnet_background.svg", "wide_image.png", 300, 300)]
			//[InlineData(0.5, 1, "dotnet_background.svg", "tall_image.png", 150, 150)]
			//[InlineData(0.5, 1, "dotnet_background.svg", "wide_image.png", 150, 150)]
			//[InlineData(1, 0.5, "dotnet_background.svg", "tall_image.png", 300, 300)]
			//[InlineData(1, 0.5, "dotnet_background.svg", "wide_image.png", 300, 300)]
			//[InlineData(1, 1, "tall_image.png", "camera.svg", 300, 300)]
			//[InlineData(0.5, 1, "tall_image.png", "camera.svg", 150, 150)]
			//[InlineData(1, 0.5, "tall_image.png", "camera.svg", 300, 300)]
			//[InlineData(1, 1, "wide_image.png", "camera.svg", 300, 300)]
			//[InlineData(0.5, 1, "wide_image.png", "camera.svg", 150, 150)]
			//[InlineData(1, 0.5, "wide_image.png", "camera.svg", 300, 300)]
			//public void DiffPropoprtionWithDpiSize(double dpi, double fgScale, string bg, string fg, int exWidth, int exHeight)
			//{
			//	var info = new ResizeImageInfo
			//	{
			//		Filename = "images/" + bg,
			//		ForegroundFilename = "images/" + fg,
			//		ForegroundScale = fgScale,
			//		IsAppIcon = true,
			//		Color = SKColors.Orange,
			//	};

			//	var tools = new SkiaSharpAppIconTools(info, Logger);
			//	var dpiPath = new DpiPath("", (decimal)dpi, size: new SKSize(300, 300));

			//	tools.Resize(dpiPath, DestinationFilename);

			//	AssertFileSize(DestinationFilename, exWidth, exHeight);
			//}
			#endregion
		}

		[Collection(TargetPlatformCollection.Name)]
		public class ExecuteForiOS : ExecuteForApp
		{
			ResizetizeImages_v0 GetNewTask(params ITaskItem[] items) =>
				GetNewTask("ios", items);

			[Fact]
			public void NoItemsSucceed()
			{
				var task = GetNewTask();

				var success = task.Execute();

				Assert.True(success, LogErrorEvents.FirstOrDefault()?.Message);
			}

			[Fact]
			public void NullItemsSucceed()
			{
				var task = GetNewTask(null);

				var success = task.Execute();

				Assert.True(success, LogErrorEvents.FirstOrDefault()?.Message);
			}

			[Fact]
			public void NonExistantFileFails()
			{
				var items = new[]
				{
					new TaskItem("non-existant.png"),
				};

				var task = GetNewTask(items);

				var success = task.Execute();

				Assert.False(success);
			}

			[Fact]
			public void ValidFileSucceeds()
			{
				var items = new[]
				{
					new TaskItem("images/camera.png"),
				};

				var task = GetNewTask(items);

				var success = task.Execute();

				Assert.True(success, LogErrorEvents.FirstOrDefault()?.Message);
			}

			[Theory]
			[InlineData("camera", null, "camera")]
			[InlineData("camera", "", "camera")]
			[InlineData("camera", "camera", "camera")]
			[InlineData("camera", "camera.png", "camera")]
			// Should we remove the `folder` path or keep it? We do keep for images, should we do it for icons?
			//[InlineData("camera", "folder/camera.png", "camera")]
			[InlineData("camera", "the_alias", "the_alias")]
			[InlineData("camera", "the_alias.png", "the_alias")]
			//[InlineData("camera", "folder/the_alias.png", "the_alias")]
			[InlineData("camera_color", null, "camera_color")]
			[InlineData("camera_color", "", "camera_color")]
			[InlineData("camera_color", "camera_color", "camera_color")]
			[InlineData("camera_color", "camera_color.png", "camera_color")]
			//[InlineData("camera_color", "folder/camera_color.png", "camera_color")]
			[InlineData("camera_color", "the_alias", "the_alias")]
			[InlineData("camera_color", "the_alias.png", "the_alias")]
			//[InlineData("camera_color", "folder/the_alias.png", "the_alias")]
			public void SingleRasterAppIconWithOnlyPathSucceedsWithoutVectors(string name, string alias, string outputName)
			{
				var items = new[]
				{
					new TaskItem($"images/{name}.png", new Dictionary<string, string>
					{
						["IsAppIcon"] = bool.TrueString,
						["Link"] = alias,
					}),
				};

				var task = GetNewTask(items);
				var success = task.Execute();
				Assert.True(success, LogErrorEvents.FirstOrDefault()?.Message);

				AssertFileSize($"Assets.xcassets/{outputName}.appiconset/{outputName}20x20@2x.png", 40, 40);
				AssertFileSize($"Assets.xcassets/{outputName}.appiconset/{outputName}20x20@3x.png", 60, 60);
				AssertFileSize($"Assets.xcassets/{outputName}.appiconset/{outputName}60x60@2x.png", 120, 120);
				AssertFileSize($"Assets.xcassets/{outputName}.appiconset/{outputName}60x60@3x.png", 180, 180);
				AssertFileSize($"Assets.xcassets/{outputName}.appiconset/{outputName}ItunesArtwork.png", 1024, 1024);

				AssertFileExists($"Assets.xcassets/{outputName}.appiconset/Contents.json");

				AssertFileContains($"Assets.xcassets/{outputName}.appiconset/Contents.json",
					$"\"filename\": \"{outputName}20x20@2x.png\"",
					$"\"size\": \"20x20\",");
			}

			// Should we remove the `folder` path or keep it? We do keep for images, should we do it for icons?
			[Theory]
			[InlineData("appicon", null, "appicon")]
			[InlineData("appicon", "", "appicon")]
			[InlineData("appicon", "appicon", "appicon")]
			[InlineData("appicon", "appicon.png", "appicon")]
			//[InlineData("appicon", "folder/appicon.png", "appicon")]
			[InlineData("appicon", "the_alias", "the_alias")]
			[InlineData("appicon", "the_alias.png", "the_alias")]
			//[InlineData("appicon", "folder/the_alias.png", "the_alias")]
			[InlineData("camera", null, "camera")]
			[InlineData("camera", "", "camera")]
			[InlineData("camera", "camera", "camera")]
			[InlineData("camera", "camera.png", "camera")]
			//[InlineData("camera", "folder/camera.png", "camera")]
			[InlineData("camera", "the_alias", "the_alias")]
			[InlineData("camera", "the_alias.png", "the_alias")]
			//[InlineData("camera", "folder/the_alias.png", "the_alias")]
			[InlineData("camera_color", null, "camera_color")]
			[InlineData("camera_color", "", "camera_color")]
			[InlineData("camera_color", "camera_color", "camera_color")]
			[InlineData("camera_color", "camera_color.png", "camera_color")]
			//[InlineData("camera_color", "folder/camera_color.png", "camera_color")]
			[InlineData("camera_color", "the_alias", "the_alias")]
			[InlineData("camera_color", "the_alias.png", "the_alias")]
			//[InlineData("camera_color", "folder/the_alias.png", "the_alias")]
			public void SingleVectorAppIconWithOnlyPathSucceedsWithVectors(string name, string alias, string outputName)
			{
				var items = new[]
				{
					new TaskItem($"images/{name}.svg", new Dictionary<string, string>
					{
						["IsAppIcon"] = bool.TrueString,
						["Link"] = alias,
					}),
				};

				var task = GetNewTask(items);
				var success = task.Execute();
				Assert.True(success, LogErrorEvents.FirstOrDefault()?.Message);

				AssertFileSize($"Assets.xcassets/{outputName}.appiconset/{outputName}20x20@2x.png", 40, 40);
				AssertFileSize($"Assets.xcassets/{outputName}.appiconset/{outputName}20x20@3x.png", 60, 60);
				AssertFileSize($"Assets.xcassets/{outputName}.appiconset/{outputName}60x60@2x.png", 120, 120);
				AssertFileSize($"Assets.xcassets/{outputName}.appiconset/{outputName}60x60@3x.png", 180, 180);
				AssertFileSize($"Assets.xcassets/{outputName}.appiconset/{outputName}ItunesArtwork.png", 1024, 1024);

				AssertFileExists($"Assets.xcassets/{outputName}.appiconset/Contents.json");

				AssertFileContains($"Assets.xcassets/{outputName}.appiconset/Contents.json",
					$"\"filename\": \"{outputName}20x20@2x.png\"",
					$"\"size\": \"20x20\",");
			}
		}

		[Collection(TargetPlatformCollection.Name)]
		public class ExecuteFortvOS : ExecuteForApp
		{
			const string BrandAssets = "Assets.xcassets/appicon.brandassets";

			ResizetizeImages_v0 GetNewTask(params ITaskItem[] items) =>
				GetNewTask("tvos", items);

			static ITaskItem AppIcon(Dictionary<string, string> metadata = null)
			{
				metadata ??= new();
				metadata["IsAppIcon"] = bool.TrueString;
				metadata["ForegroundFile"] = "images/appiconfg.svg";

				return new TaskItem("images/appicon.svg", metadata);
			}

			[Fact]
			public void AppIconGeneratesLayeredBrandAssets()
			{
				var task = GetNewTask(AppIcon());
				Assert.True(task.Execute(), LogErrorEvents.FirstOrDefault()?.Message);

				foreach (var layer in new[] { "Front", "Back" })
				{
					AssertFileSize($"{BrandAssets}/App Icon.imagestack/{layer}.imagestacklayer/Content.imageset/appicon{layer}@1x.png", 400, 240);
					AssertFileSize($"{BrandAssets}/App Icon.imagestack/{layer}.imagestacklayer/Content.imageset/appicon{layer}@2x.png", 800, 480);
					AssertFileSize($"{BrandAssets}/App Icon - App Store.imagestack/{layer}.imagestacklayer/Content.imageset/appicon{layer}@1x.png", 1280, 768);
					AssertFileExists($"{BrandAssets}/App Icon.imagestack/{layer}.imagestacklayer/Contents.json");
				}

				AssertFileSize($"{BrandAssets}/Top Shelf Image.imageset/appiconTopShelf@1x.png", 1920, 720);
				AssertFileSize($"{BrandAssets}/Top Shelf Image.imageset/appiconTopShelf@2x.png", 3840, 1440);
				AssertFileSize($"{BrandAssets}/Top Shelf Image Wide.imageset/appiconTopShelf@1x.png", 2320, 720);
				AssertFileSize($"{BrandAssets}/Top Shelf Image Wide.imageset/appiconTopShelf@2x.png", 4640, 1440);

				AssertFileContains($"{BrandAssets}/App Icon.imagestack/Contents.json",
					"\"filename\": \"Front.imagestacklayer\"",
					"\"filename\": \"Back.imagestacklayer\"");
				AssertFileContains($"{BrandAssets}/App Icon.imagestack/Front.imagestacklayer/Content.imageset/Contents.json",
					"\"idiom\": \"tv\"",
					"\"filename\": \"appiconFront@2x.png\"",
					"\"scale\": \"2x\"");
			}

			[Fact]
			public void BrandAssetsContentsListsIconsAndTopShelf()
			{
				var task = GetNewTask(AppIcon());
				Assert.True(task.Execute(), LogErrorEvents.FirstOrDefault()?.Message);

				var contents = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(Path.Combine(DestinationDirectory, BrandAssets, "Contents.json")));
				var assets = contents["assets"].AsArray()
					.Select(a => (Filename: (string)a["filename"], Role: (string)a["role"], Size: (string)a["size"], Idiom: (string)a["idiom"]))
					.ToArray();

				Assert.Equal(
					new[]
					{
						("App Icon - App Store.imagestack", "primary-app-icon", "1280x768", "tv"),
						("App Icon.imagestack", "primary-app-icon", "400x240", "tv"),
						("Top Shelf Image Wide.imageset", "top-shelf-image-wide", "2320x720", "tv"),
						("Top Shelf Image.imageset", "top-shelf-image", "1920x720", "tv"),
					},
					assets);
			}

			[Fact]
			public void EveryGeneratedFileIsReported()
			{
				var task = GetNewTask(AppIcon());
				Assert.True(task.Execute(), LogErrorEvents.FirstOrDefault()?.Message);

				var reported = task.CopiedResources.Select(r => Path.GetFullPath(r.ItemSpec)).ToHashSet();
				var generated = Directory.GetFiles(Path.Combine(DestinationDirectory, BrandAssets), "*", SearchOption.AllDirectories)
					.Select(Path.GetFullPath);

				Assert.All(generated, file => Assert.Contains(file, reported));
			}

			[Fact]
			public void BackLayerIsOpaqueAndFrontLayerIsTransparentAroundTheForeground()
			{
				var task = GetNewTask(AppIcon(new() { ["Color"] = "#FF0000" }));
				Assert.True(task.Execute(), LogErrorEvents.FirstOrDefault()?.Message);

				using var back = SKBitmap.Decode(Path.Combine(DestinationDirectory, BrandAssets, "App Icon.imagestack/Back.imagestacklayer/Content.imageset/appiconBack@1x.png"));
				Assert.All(new[] { back.GetPixel(0, 0), back.GetPixel(399, 239), back.GetPixel(200, 120) }, p => Assert.Equal(255, p.Alpha));

				// The foreground is fitted into the centered 240x240 square, so the far left and right stay empty
				using var front = SKBitmap.Decode(Path.Combine(DestinationDirectory, BrandAssets, "App Icon.imagestack/Front.imagestacklayer/Content.imageset/appiconFront@1x.png"));
				Assert.Equal(0, front.GetPixel(10, 120).Alpha);
				Assert.Equal(0, front.GetPixel(389, 120).Alpha);
			}

			[Fact]
			public void ForegroundOnlyIconFallsBackToSolidBackLayer()
			{
				var items = new[]
				{
					new TaskItem("images/appiconfg.svg", new Dictionary<string, string>
					{
						["IsAppIcon"] = bool.TrueString,
						["Color"] = "#0000FF",
					}),
				};

				var task = GetNewTask(items);
				Assert.True(task.Execute(), LogErrorEvents.FirstOrDefault()?.Message);

				using var back = SKBitmap.Decode(Path.Combine(DestinationDirectory, "Assets.xcassets/appiconfg.brandassets/App Icon.imagestack/Back.imagestacklayer/Content.imageset/appiconfgBack@1x.png"));
				Assert.Equal(SKColors.Blue, back.GetPixel(0, 0));
				Assert.Equal(SKColors.Blue, back.GetPixel(200, 120));
			}

			[Fact]
			public void UpToDateBrandAssetsAreNotRedrawn()
			{
				Directory.CreateDirectory(DestinationDirectory);
				var inputsFile = Path.Combine(DestinationDirectory, "unoimage.inputs");
				File.WriteAllText(inputsFile, string.Empty);

				var first = GetNewTask(AppIcon());
				first.InputsFile = new[] { inputsFile, inputsFile };
				Assert.True(first.Execute(), LogErrorEvents.FirstOrDefault()?.Message);

				var topShelf = Path.Combine(DestinationDirectory, BrandAssets, "Top Shelf Image Wide.imageset/appiconTopShelf@2x.png");
				var written = File.GetLastWriteTimeUtc(topShelf);
				LogMessageEvents.Clear();

				var second = GetNewTask(AppIcon());
				second.InputsFile = new[] { inputsFile, inputsFile };
				Assert.True(second.Execute(), LogErrorEvents.FirstOrDefault()?.Message);

				Assert.Equal(written, File.GetLastWriteTimeUtc(topShelf));
				Assert.Contains(LogMessageEvents, m => m.Message.StartsWith("Skipping `", StringComparison.Ordinal) && m.Message.Contains("appiconTopShelf@2x.png"));
				Assert.Contains(second.CopiedResources, r => Path.GetFullPath(r.ItemSpec) == Path.GetFullPath(topShelf));
			}

			[Fact]
			public void RenamedIconRemovesTheOldBrandAssets()
			{
				Assert.True(GetNewTask(AppIcon()).Execute(), LogErrorEvents.FirstOrDefault()?.Message);
				Assert.True(Directory.Exists(Path.Combine(DestinationDirectory, BrandAssets)));

				var renamed = new TaskItem("images/appiconfg.svg", new Dictionary<string, string> { ["IsAppIcon"] = bool.TrueString });
				Assert.True(GetNewTask(renamed).Execute(), LogErrorEvents.FirstOrDefault()?.Message);

				Assert.False(Directory.Exists(Path.Combine(DestinationDirectory, BrandAssets)));
				Assert.True(Directory.Exists(Path.Combine(DestinationDirectory, "Assets.xcassets/appiconfg.brandassets")));
			}

			[Theory]
			[InlineData("Transparent")]
			[InlineData("#80FF0000")]
			public void TranslucentColorStillGivesOpaqueBackLayerAndTopShelf(string color)
			{
				var items = new[]
				{
					new TaskItem("images/appiconfg.svg", new Dictionary<string, string>
					{
						["IsAppIcon"] = bool.TrueString,
						["Color"] = color,
					}),
				};

				var task = GetNewTask(items);
				Assert.True(task.Execute(), LogErrorEvents.FirstOrDefault()?.Message);

				const string brandAssets = "Assets.xcassets/appiconfg.brandassets";
				using var back = SKBitmap.Decode(Path.Combine(DestinationDirectory, brandAssets, "App Icon.imagestack/Back.imagestacklayer/Content.imageset/appiconfgBack@1x.png"));
				using var topShelf = SKBitmap.Decode(Path.Combine(DestinationDirectory, brandAssets, "Top Shelf Image.imageset/appiconfgTopShelf@1x.png"));

				Assert.Equal(255, back.GetPixel(0, 0).Alpha);
				Assert.Equal(255, back.GetPixel(200, 120).Alpha);
				Assert.Equal(255, topShelf.GetPixel(0, 0).Alpha);
			}

			[Fact]
			public void TvOSForegroundScaleShrinksTheForeground()
			{
				SKRectI ForegroundBounds(string scale)
				{
					var metadata = new Dictionary<string, string>();
					if (scale is not null)
					{
						metadata["TvOSForegroundScale"] = scale;
					}

					var task = GetNewTask(AppIcon(metadata));
					Assert.True(task.Execute(), LogErrorEvents.FirstOrDefault()?.Message);

					using var front = SKBitmap.Decode(Path.Combine(DestinationDirectory, BrandAssets, "App Icon.imagestack/Front.imagestacklayer/Content.imageset/appiconFront@1x.png"));
					return OpaqueBounds(front);
				}

				var full = ForegroundBounds(null);
				var half = ForegroundBounds("0.5");

				Assert.True(half.Width < full.Width * 0.6, $"Expected {half} to be about half of {full}");
				Assert.True(half.Height < full.Height * 0.6, $"Expected {half} to be about half of {full}");
			}

			static SKRectI OpaqueBounds(SKBitmap bitmap)
			{
				int left = bitmap.Width, top = bitmap.Height, right = -1, bottom = -1;

				for (var y = 0; y < bitmap.Height; y++)
				{
					for (var x = 0; x < bitmap.Width; x++)
					{
						if (bitmap.GetPixel(x, y).Alpha > 0)
						{
							left = Math.Min(left, x);
							top = Math.Min(top, y);
							right = Math.Max(right, x);
							bottom = Math.Max(bottom, y);
						}
					}
				}

				return new SKRectI(left, top, right + 1, bottom + 1);
			}
		}

		[Collection(TargetPlatformCollection.Name)]
		public class ExecuteForWindows : ExecuteForApp
		{
			ResizetizeImages_v0 GetNewTask(params ITaskItem[] items) =>
				GetNewTask("uwp", items);

			[Fact]
			public void NoItemsSucceed()
			{
				var task = GetNewTask();

				var success = task.Execute();

				Assert.True(success, LogErrorEvents.FirstOrDefault()?.Message);
			}

			[Fact]
			public void NullItemsSucceed()
			{
				var task = GetNewTask(null);

				var success = task.Execute();

				Assert.True(success, LogErrorEvents.FirstOrDefault()?.Message);
			}

			[Fact]
			public void NonExistantFileFails()
			{
				var items = new[]
				{
					new TaskItem("non-existant.png"),
				};

				var task = GetNewTask(items);

				var success = task.Execute();

				Assert.False(success);
			}

			[Fact]
			public void ValidFileSucceeds()
			{
				var items = new[]
				{
					new TaskItem("images/camera.png"),
				};

				var task = GetNewTask(items);

				var success = task.Execute();

				Assert.True(success, LogErrorEvents.FirstOrDefault()?.Message);
			}

			[Fact]
			public void SingleImageWithOnlyPathSucceeds()
			{
				var items = new[]
				{
					new TaskItem("images/camera.png", ResizeMetadata),
				};

				var task = GetNewTask(items);
				var success = task.Execute();
				Assert.True(success, LogErrorEvents.FirstOrDefault()?.Message);

				AssertFileSize("camera.scale-100.png", 1792, 1792);
				AssertFileSize("camera.scale-200.png", 3584, 3584);
			}

			[Fact]
			public void TwoImagesWithOnlyPathSucceed()
			{
				var items = new[]
				{
					new TaskItem("images/camera.png", ResizeMetadata),
					new TaskItem("images/camera_color.png", ResizeMetadata),
				};

				var task = GetNewTask(items);
				var success = task.Execute();
				Assert.True(success, LogErrorEvents.FirstOrDefault()?.Message);

				AssertFileSize("camera.scale-100.png", 1792, 1792);
				AssertFileSize("camera_color.scale-100.png", 256, 256);

				AssertFileSize("camera.scale-200.png", 3584, 3584);
				AssertFileSize("camera_color.scale-200.png", 512, 512);
			}

			[Fact]
			public void ImageWithOnlyPathHasMetadata()
			{
				var items = new[]
				{
					new TaskItem("images/camera.png", ResizeMetadata),
				};

				var task = GetNewTask(items);
				var success = task.Execute();
				Assert.True(success, LogErrorEvents.FirstOrDefault()?.Message);

				var copied = task.CopiedResources;
				Assert.Equal(items.Length * DpiPath.Windows.Image.Length, copied.Length);

				var mdpi = GetCopiedResource(task, "camera.scale-100.png");
				Assert.Equal("", mdpi.GetMetadata("_ResizetizerDpiPath"));
				Assert.Equal("1.0", mdpi.GetMetadata("_ResizetizerDpiScale"));

				var xhdpi = GetCopiedResource(task, "camera.scale-200.png");
				Assert.Equal("", xhdpi.GetMetadata("_ResizetizerDpiPath"));
				Assert.Equal("2.0", xhdpi.GetMetadata("_ResizetizerDpiScale"));
			}

			[Fact]
			public void TwoImagesWithOnlyPathHasMetadata()
			{
				var items = new[]
				{
					new TaskItem("images/camera.png", ResizeMetadata),
					new TaskItem("images/camera_color.png", ResizeMetadata),
				};

				var task = GetNewTask(items);
				var success = task.Execute();
				Assert.True(success, LogErrorEvents.FirstOrDefault()?.Message);

				var copied = task.CopiedResources;
				Assert.Equal(items.Length * DpiPath.Windows.Image.Length, copied.Length);

				var mdpi = GetCopiedResource(task, "camera.scale-100.png");
				Assert.Equal("", mdpi.GetMetadata("_ResizetizerDpiPath"));
				Assert.Equal("1.0", mdpi.GetMetadata("_ResizetizerDpiScale"));

				var xhdpi = GetCopiedResource(task, "camera.scale-200.png");
				Assert.Equal("", xhdpi.GetMetadata("_ResizetizerDpiPath"));
				Assert.Equal("2.0", xhdpi.GetMetadata("_ResizetizerDpiScale"));

				mdpi = GetCopiedResource(task, "camera_color.scale-100.png");
				Assert.Equal("", mdpi.GetMetadata("_ResizetizerDpiPath"));
				Assert.Equal("1.0", mdpi.GetMetadata("_ResizetizerDpiScale"));

				xhdpi = GetCopiedResource(task, "camera_color.scale-200.png");
				Assert.Equal("", xhdpi.GetMetadata("_ResizetizerDpiPath"));
				Assert.Equal("2.0", xhdpi.GetMetadata("_ResizetizerDpiScale"));
			}

			[Theory]
			[InlineData(null, "camera")]
			[InlineData("", "camera")]
			[InlineData("camera", "camera")]
			[InlineData("camera.png", "camera")]
			[InlineData("folder/camera.png", "camera")]
			[InlineData("the_alias", "the_alias")]
			[InlineData("the_alias.png", "the_alias")]
			[InlineData("folder/the_alias.png", "the_alias")]
			public void SingleImageWithBaseSizeSucceeds(string alias, string outputName)
			{
				var items = new[]
				{
					new TaskItem("images/camera.png", new Dictionary<string, string>
					{
						["BaseSize"] = "44",
						["Link"] = alias,
					}),
				};

				var task = GetNewTask(items);
				var success = task.Execute();
				Assert.True(success, LogErrorEvents.FirstOrDefault()?.Message);
				var path = GetOutputPath(alias, outputName);
				AssertFileSize($"{path}.scale-100.png", 44, 44);
				AssertFileSize($"{path}.scale-200.png", 88, 88);


				static string GetOutputPath(string alias, string outputName)
				{
					if (string.IsNullOrWhiteSpace(alias))
					{
						return outputName;
					}

					var pieces = alias.Split('/').ToList();
					pieces.RemoveAt(pieces.Count - 1);

					string path = string.Empty;

					foreach (var piece in pieces)
					{
						path = string.Concat(path, piece, "/");
					}

					return path + outputName;

				}
			}

			[Theory(Skip = "App icon for Windows is in WIP mode")]
			[InlineData("camera", null, "camera")]
			[InlineData("camera", "", "camera")]
			[InlineData("camera", "camera", "camera")]
			[InlineData("camera", "camera.png", "camera")]
			[InlineData("camera", "folder/camera.png", "camera")]
			[InlineData("camera", "the_alias", "the_alias")]
			[InlineData("camera", "the_alias.png", "the_alias")]
			[InlineData("camera", "folder/the_alias.png", "the_alias")]
			[InlineData("camera_color", null, "camera_color")]
			[InlineData("camera_color", "", "camera_color")]
			[InlineData("camera_color", "camera_color", "camera_color")]
			[InlineData("camera_color", "camera_color.png", "camera_color")]
			[InlineData("camera_color", "folder/camera_color.png", "camera_color")]
			[InlineData("camera_color", "the_alias", "the_alias")]
			[InlineData("camera_color", "the_alias.png", "the_alias")]
			[InlineData("camera_color", "folder/the_alias.png", "the_alias")]
			public void SingleRasterAppIconWithOnlyPathSucceedsWithoutVectors(string name, string alias, string outputName)
			{
				var items = new[]
				{
					new TaskItem($"images/{name}.png", new Dictionary<string, string>
					{
						["IsAppIcon"] = bool.TrueString,
						["Link"] = alias,
					}),
				};

				var task = GetNewTask(items);
				var success = task.Execute();
				Assert.True(success, LogErrorEvents.FirstOrDefault()?.Message);

				AssertFileSize($"{outputName}Logo.scale-100.png", 44, 44);
				AssertFileSize($"{outputName}Logo.scale-125.png", 55, 55);
				AssertFileSize($"{outputName}Logo.scale-200.png", 88, 88);

				AssertFileSize($"{outputName}StoreLogo.scale-100.png", 50, 50);
				AssertFileSize($"{outputName}StoreLogo.scale-200.png", 100, 100);

				AssertFileSize($"{outputName}MediumTile.scale-100.png", 150, 150);
				AssertFileSize($"{outputName}MediumTile.scale-150.png", 225, 225);
			}

			[Theory(Skip = "App icon for Windows is in WIP mode")]
			[InlineData("appicon", null, "appicon")]
			[InlineData("appicon", "", "appicon")]
			[InlineData("appicon", "appicon", "appicon")]
			[InlineData("appicon", "appicon.png", "appicon")]
			[InlineData("appicon", "folder/appicon.png", "appicon")]
			[InlineData("appicon", "the_alias", "the_alias")]
			[InlineData("appicon", "the_alias.png", "the_alias")]
			[InlineData("appicon", "folder/the_alias.png", "the_alias")]
			[InlineData("camera", null, "camera")]
			[InlineData("camera", "", "camera")]
			[InlineData("camera", "camera", "camera")]
			[InlineData("camera", "camera.png", "camera")]
			[InlineData("camera", "folder/camera.png", "camera")]
			[InlineData("camera", "the_alias", "the_alias")]
			[InlineData("camera", "the_alias.png", "the_alias")]
			[InlineData("camera", "folder/the_alias.png", "the_alias")]
			[InlineData("camera_color", null, "camera_color")]
			[InlineData("camera_color", "", "camera_color")]
			[InlineData("camera_color", "camera_color", "camera_color")]
			[InlineData("camera_color", "camera_color.png", "camera_color")]
			[InlineData("camera_color", "folder/camera_color.png", "camera_color")]
			[InlineData("camera_color", "the_alias", "the_alias")]
			[InlineData("camera_color", "the_alias.png", "the_alias")]
			[InlineData("camera_color", "folder/the_alias.png", "the_alias")]
			public void SingleVectorAppIconWithOnlyPathSucceedsWithVectors(string name, string alias, string outputName)
			{
				var items = new[]
				{
					new TaskItem($"images/{name}.svg", new Dictionary<string, string>
					{
						["IsAppIcon"] = bool.TrueString,
						["Link"] = alias,
					}),
				};

				var task = GetNewTask(items);
				var success = task.Execute();
				Assert.True(success, LogErrorEvents.FirstOrDefault()?.Message);

				AssertFileSize($"{outputName}Logo.scale-100.png", 44, 44);
				AssertFileSize($"{outputName}Logo.scale-125.png", 55, 55);
				AssertFileSize($"{outputName}Logo.scale-200.png", 88, 88);

				AssertFileSize($"{outputName}StoreLogo.scale-100.png", 50, 50);
				AssertFileSize($"{outputName}StoreLogo.scale-200.png", 100, 100);

				AssertFileSize($"{outputName}MediumTile.scale-100.png", 150, 150);
				AssertFileSize($"{outputName}MediumTile.scale-150.png", 225, 225);
			}

			[Theory]
			[InlineData("dotnet_logo", "dotnet_background")]
			public void AppIconWithBackgroundSucceedsWithVectors(string fg, string bg)
			{
				var items = new[]
				{
					new TaskItem($"images/{bg}.svg", new Dictionary<string, string>
					{
						["IsAppIcon"] = bool.TrueString,
						["ForegroundFile"] = $"images/{fg}.svg",
						["Color"] = $"#512BD4",
					}),
				};

				var task = GetNewTask(items);
				var success = task.Execute();
				Assert.True(success, LogErrorEvents.FirstOrDefault()?.Message);

				AssertFileSize($"{bg}Logo.scale-100.png", 44, 44);
				AssertFileSize($"{bg}Logo.scale-125.png", 55, 55);
				AssertFileSize($"{bg}Logo.scale-200.png", 88, 88);

				AssertFileSize($"{bg}StoreLogo.scale-100.png", 50, 50);
				AssertFileSize($"{bg}StoreLogo.scale-200.png", 100, 100);

				AssertFileSize($"{bg}MediumTile.scale-100.png", 150, 150);
				AssertFileSize($"{bg}MediumTile.scale-150.png", 225, 225);

				AssertFileSize($"{bg}WideTile.scale-100.png", 310, 150);
				AssertFileSize($"{bg}WideTile.scale-200.png", 620, 300);
			}

			[Fact]
			public void ColorsInCssCanBeUsed()
			{
				var items = new[]
				{
					new TaskItem($"images/not_working.svg"),
				};

				var task = GetNewTask(items);
				var success = task.Execute();
				Assert.True(success, LogErrorEvents.FirstOrDefault()?.Message);

				AssertFileSize("not_working.scale-100.png", 24, 24);

				AssertFileContains("not_working.scale-100.png", 0xFF71559B, 2, 6);
			}

			[Theory]
			[InlineData("android")]
			[InlineData("uwp")]
			[InlineData("ios")]
			[InlineData("wasm")]
			[InlineData("wpf")]
			public void GenerationSkippedOnIncrementalBuild(string platform)
			{
				var inputsFile = WriteInputsFile();
				var items = new[]
				{
					new TaskItem("images/dotnet_logo.svg", new Dictionary<string, string>
					{
						["IsAppIcon"] = bool.TrueString,
						["ForegroundFile"] = $"images/dotnet_foreground.svg",
						["Link"] = "appicon",
						["BackgroundFile"] = $"images/dotnet_background.svg",
					}),
				};

				var task = GetAppIconTask(platform, inputsFile, items);
				var success = task.Execute();
				Assert.True(success, LogErrorEvents.FirstOrDefault()?.Message);

				LogErrorEvents.Clear();
				LogMessageEvents.Clear();
				task = GetAppIconTask(platform, inputsFile, items);
				success = task.Execute();
				Assert.True(success, LogErrorEvents.FirstOrDefault()?.Message);

				Assert.True(LogMessageEvents.Any(x => x.Message.Contains("Skipping ", StringComparison.OrdinalIgnoreCase)), $"Image generation should have been skipped.");
				if (platform is "uwp" or "wasm" or "wpf")
				{
					var expectedIco = GetAppIconIcoPath(platform);
					Assert.Contains(LogMessageEvents, m => m.Message.Contains("Skipping ", StringComparison.OrdinalIgnoreCase) && m.Message.Contains(expectedIco, StringComparison.OrdinalIgnoreCase));
				}
			}

			string[] WriteInputsFile()
			{
				Directory.CreateDirectory(DestinationDirectory);

				var inputsFile = Path.Combine(DestinationDirectory, "unoimage.inputs");
				var splashInputsFile = Path.Combine(DestinationDirectory, "unosplash.inputs");
				File.WriteAllText(inputsFile, string.Empty);
				File.WriteAllText(splashInputsFile, string.Empty);
				File.SetLastWriteTimeUtc(splashInputsFile, DateTime.UtcNow.AddHours(-1));
				return new[] { inputsFile, splashInputsFile };
			}

			string GetAppIconIcoPath(string platform) =>
				platform == "wasm"
					? Path.Combine(DestinationDirectory, "AppIcons", "favicon.ico")
					: Path.Combine(DestinationDirectory, "r", "appicon.ico");

			ResizetizeImages_v0 GetAppIconTask(string platform, string[] inputsFile, params ITaskItem[] items)
			{
				var task = GetNewTask(platform, items);
				task.IntermediateOutputPath = Path.Combine(DestinationDirectory, "r");
				task.IntermediateOutputIconPath = Path.Combine(DestinationDirectory, "AppIcons");
				task.InputsFile = inputsFile;
				return task;
			}

			[Theory]
			[InlineData("uwp")]
			[InlineData("wasm")]
			public void SingleImageAppIconIcoRegeneratedWhenSourceChanges(string platform)
			{
				var firstSource = Path.Combine(DestinationDirectory, "first.svg");
				var secondSource = Path.Combine(DestinationDirectory, "second.png");
				var inputsFile = WriteInputsFile();
				File.Copy("images/appiconfg.svg", firstSource);
				File.Copy("images/camera.png", secondSource);

				ITaskItem[] ItemsFor(string path) => new[]
				{
					new TaskItem(path, new Dictionary<string, string>
					{
						["IsAppIcon"] = bool.TrueString,
						["Link"] = "appicon",
					}),
				};

				var first = GetAppIconTask(platform, inputsFile, ItemsFor(firstSource));
				Assert.True(first.Execute(), LogErrorEvents.FirstOrDefault()?.Message);

				var icoPath = GetAppIconIcoPath(platform);
				Assert.True(File.Exists(icoPath), $"Expected generated ico: {icoPath}");
				var otherIcoPath = GetAppIconIcoPath(platform == "wasm" ? "uwp" : "wasm");
				Assert.False(File.Exists(otherIcoPath), $"Did not expect wrong-platform ico: {otherIcoPath}");
				var firstBytes = File.ReadAllBytes(icoPath);

				var past = DateTime.UtcNow.AddMinutes(-10);
				File.SetLastWriteTimeUtc(secondSource, past);
				File.SetLastWriteTimeUtc(icoPath, past.AddMinutes(5));
				File.SetLastWriteTimeUtc(inputsFile[0], DateTime.UtcNow.AddMinutes(1));
				LogMessageEvents.Clear();

				var second = GetAppIconTask(platform, inputsFile, ItemsFor(secondSource));
				Assert.True(second.Execute(), LogErrorEvents.FirstOrDefault()?.Message);

				var secondBytes = File.ReadAllBytes(icoPath);
				Assert.False(firstBytes.SequenceEqual(secondBytes), "Expected .ico bytes to reflect the new icon source.");
				Assert.DoesNotContain(LogMessageEvents, m => m.Message.Contains("Skipping ", StringComparison.OrdinalIgnoreCase) && m.Message.Contains(icoPath, StringComparison.OrdinalIgnoreCase));
			}

			[Theory]
			[InlineData("uwp")]
			[InlineData("wasm")]
			public void SingleImageAppIconIcoRegeneratedWhenSourceTouched(string platform)
			{
				var source = Path.Combine(DestinationDirectory, "appicon.png");
				var inputsFile = WriteInputsFile();
				File.Copy("images/camera_color.png", source);

				ITaskItem[] Items() => new[]
				{
					new TaskItem(source, new Dictionary<string, string>
					{
						["IsAppIcon"] = bool.TrueString,
					}),
				};

				var first = GetAppIconTask(platform, inputsFile, Items());
				Assert.True(first.Execute(), LogErrorEvents.FirstOrDefault()?.Message);

				var icoPath = GetAppIconIcoPath(platform);
				var firstBytes = File.ReadAllBytes(icoPath);
				var past = DateTime.UtcNow.AddMinutes(-5);
				File.SetLastWriteTimeUtc(inputsFile[0], past);
				File.SetLastWriteTimeUtc(icoPath, past.AddMinutes(1));

				File.Copy("images/camera.png", source, overwrite: true);
				File.SetLastWriteTimeUtc(source, DateTime.UtcNow.AddMinutes(1));
				LogMessageEvents.Clear();

				var second = GetAppIconTask(platform, inputsFile, Items());
				Assert.True(second.Execute(), LogErrorEvents.FirstOrDefault()?.Message);

				var secondBytes = File.ReadAllBytes(icoPath);
				Assert.False(firstBytes.SequenceEqual(secondBytes), "Expected .ico bytes to regenerate after foreground image update.");
				Assert.DoesNotContain(LogMessageEvents, m => m.Message.Contains("Skipping ", StringComparison.OrdinalIgnoreCase) && m.Message.Contains(icoPath, StringComparison.OrdinalIgnoreCase));
			}

			[Theory]
			[InlineData("uwp")]
			[InlineData("wasm")]
			public void SingleImageAppIconIcoRegeneratedWhenSourceTimestampUpdates(string platform)
			{
				var source = Path.Combine(DestinationDirectory, "appicon.png");
				var inputsFile = WriteInputsFile();
				File.Copy("images/camera_color.png", source);

				ITaskItem[] Items() => new[]
				{
					new TaskItem(source, new Dictionary<string, string>
					{
						["IsAppIcon"] = bool.TrueString,
					}),
				};

				var first = GetAppIconTask(platform, inputsFile, Items());
				Assert.True(first.Execute(), LogErrorEvents.FirstOrDefault()?.Message);

				var icoPath = GetAppIconIcoPath(platform);
				var past = DateTime.UtcNow.AddMinutes(-5);
				File.SetLastWriteTimeUtc(inputsFile[0], past);
				File.SetLastWriteTimeUtc(icoPath, past.AddMinutes(1));
				var baselineIcoTime = File.GetLastWriteTimeUtc(icoPath);

				// Timestamp-only touch without replacing source bytes while snapshot stays older.
				File.SetLastWriteTimeUtc(source, DateTime.UtcNow.AddMinutes(1));
				LogMessageEvents.Clear();

				var second = GetAppIconTask(platform, inputsFile, Items());
				Assert.True(second.Execute(), LogErrorEvents.FirstOrDefault()?.Message);

				Assert.True(File.GetLastWriteTimeUtc(icoPath) > baselineIcoTime, "Expected .ico timestamp to update after timestamp-only source touch.");
				Assert.DoesNotContain(LogMessageEvents, m => m.Message.Contains("Skipping ", StringComparison.OrdinalIgnoreCase) && m.Message.Contains(icoPath, StringComparison.OrdinalIgnoreCase));
			}

			[Theory]
			[InlineData("uwp", "background")]
			[InlineData("uwp", "foreground")]
			[InlineData("uwp", "inputs")]
			[InlineData("wasm", "background")]
			[InlineData("wasm", "foreground")]
			[InlineData("wasm", "inputs")]
			public void DualLayerAppIconIcoRegeneratedWhenInputChanges(string platform, string changed)
			{
				var background = Path.Combine(DestinationDirectory, "appicon.png");
				var foreground = Path.Combine(DestinationDirectory, "fg.png");
				var inputsFile = WriteInputsFile();
				File.Copy("images/loginbg.png", background);
				File.Copy("images/camera_color.png", foreground);

				ITaskItem[] Items(string foregroundScale) => new[]
				{
					new TaskItem(background, new Dictionary<string, string>
					{
						["IsAppIcon"] = bool.TrueString,
						["ForegroundFile"] = foreground,
						["ForegroundScale"] = foregroundScale,
					}),
				};

				var first = GetAppIconTask(platform, inputsFile, Items("1.0"));
				Assert.True(first.Execute(), LogErrorEvents.FirstOrDefault()?.Message);

				var icoPath = GetAppIconIcoPath(platform);
				var firstBytes = File.ReadAllBytes(icoPath);
				var past = DateTime.UtcNow.AddMinutes(-10);
				File.SetLastWriteTimeUtc(background, past);
				File.SetLastWriteTimeUtc(foreground, past);
				File.SetLastWriteTimeUtc(inputsFile[0], past);
				File.SetLastWriteTimeUtc(icoPath, past.AddMinutes(5));
				var baselineIcoTime = File.GetLastWriteTimeUtc(icoPath);

				var secondForegroundScale = "1.0";
				if (changed == "background")
				{
					File.Copy("images/camera.png", background, overwrite: true);
					File.SetLastWriteTimeUtc(background, DateTime.UtcNow.AddMinutes(1));
				}
				else if (changed == "foreground")
				{
					File.Copy("images/camera.png", foreground, overwrite: true);
					File.SetLastWriteTimeUtc(foreground, DateTime.UtcNow.AddMinutes(1));
				}
				else
				{
					secondForegroundScale = "0.5";
					File.SetLastWriteTimeUtc(inputsFile[0], DateTime.UtcNow.AddMinutes(1));
				}
				LogMessageEvents.Clear();

				var second = GetAppIconTask(platform, inputsFile, Items(secondForegroundScale));
				Assert.True(second.Execute(), LogErrorEvents.FirstOrDefault()?.Message);

				Assert.True(File.GetLastWriteTimeUtc(icoPath) > baselineIcoTime, "Expected .ico timestamp to update after regeneration.");
				Assert.False(firstBytes.SequenceEqual(File.ReadAllBytes(icoPath)), "Expected .ico bytes to change after input update.");
				Assert.DoesNotContain(LogMessageEvents, m => m.Message.Contains("Skipping ", StringComparison.OrdinalIgnoreCase) && m.Message.Contains(icoPath, StringComparison.OrdinalIgnoreCase));
			}

			[Theory]
			[InlineData("uwp", false)]
			[InlineData("uwp", true)]
			[InlineData("wasm", false)]
			[InlineData("wasm", true)]
			public void UpToDateAppIconIcoSkippedWhenInputsUnchanged(string platform, bool dualLayer)
			{
				var source = Path.Combine(DestinationDirectory, "appicon.png");
				var foreground = Path.Combine(DestinationDirectory, "fg.png");
				var inputsFile = WriteInputsFile();
				File.Copy("images/camera.png", source);
				if (dualLayer)
				{
					File.Copy("images/camera_color.png", foreground);
				}

				ITaskItem[] Items()
				{
					var metadata = new Dictionary<string, string> { ["IsAppIcon"] = bool.TrueString };
					if (dualLayer)
					{
						metadata["ForegroundFile"] = foreground;
					}
					return new[] { new TaskItem(source, metadata) };
				}

				var past = DateTime.UtcNow.AddMinutes(-5);
				File.SetLastWriteTimeUtc(source, past);
				if (dualLayer)
				{
					File.SetLastWriteTimeUtc(foreground, past);
				}
				File.SetLastWriteTimeUtc(inputsFile[0], past);

				var first = GetAppIconTask(platform, inputsFile, Items());
				Assert.True(first.Execute(), LogErrorEvents.FirstOrDefault()?.Message);

				var icoPath = GetAppIconIcoPath(platform);
				var written = File.GetLastWriteTimeUtc(icoPath);
				LogMessageEvents.Clear();

				var second = GetAppIconTask(platform, inputsFile, Items());
				Assert.True(second.Execute(), LogErrorEvents.FirstOrDefault()?.Message);

				Assert.Equal(written, File.GetLastWriteTimeUtc(icoPath));
				Assert.Contains(LogMessageEvents, m => m.Message.Contains("Skipping ", StringComparison.OrdinalIgnoreCase) && m.Message.Contains(icoPath, StringComparison.OrdinalIgnoreCase));

				// Equal timestamps must remain up to date (guards > vs >= regressions).
				File.SetLastWriteTimeUtc(icoPath, DateTime.UtcNow.AddMinutes(-2));
				var tieTimestamp = File.GetLastWriteTimeUtc(icoPath);
				File.SetLastWriteTimeUtc(source, tieTimestamp);
				if (dualLayer)
				{
					File.SetLastWriteTimeUtc(foreground, tieTimestamp);
				}
				File.SetLastWriteTimeUtc(inputsFile[0], tieTimestamp);
				Assert.Equal(tieTimestamp, File.GetLastWriteTimeUtc(source));
				if (dualLayer)
				{
					Assert.Equal(tieTimestamp, File.GetLastWriteTimeUtc(foreground));
				}
				Assert.Equal(tieTimestamp, File.GetLastWriteTimeUtc(inputsFile[0]));

				LogMessageEvents.Clear();
				var tied = GetAppIconTask(platform, inputsFile, Items());
				Assert.True(tied.Execute(), LogErrorEvents.FirstOrDefault()?.Message);

				Assert.Equal(tieTimestamp, File.GetLastWriteTimeUtc(icoPath));
				Assert.Contains(LogMessageEvents, m => m.Message.Contains("Skipping ", StringComparison.OrdinalIgnoreCase) && m.Message.Contains(icoPath, StringComparison.OrdinalIgnoreCase));
			}

			[Theory]
			[InlineData("uwp")]
			[InlineData("wasm")]
			public void SingleImageAppIconIcoRegeneratedWhenInputsSnapshotMissing(string platform)
			{
				var source = Path.Combine(DestinationDirectory, "appicon.png");
				var inputsFile = WriteInputsFile();
				File.Copy("images/camera_color.png", source);

				ITaskItem[] Items() => new[]
				{
					new TaskItem(source, new Dictionary<string, string>
					{
						["IsAppIcon"] = bool.TrueString,
						["Link"] = "appicon",
					}),
				};

				var first = GetAppIconTask(platform, inputsFile, Items());
				Assert.True(first.Execute(), LogErrorEvents.FirstOrDefault()?.Message);

				var icoPath = GetAppIconIcoPath(platform);
				Assert.True(File.Exists(icoPath), $"Expected generated ico: {icoPath}");

				var past = DateTime.UtcNow.AddMinutes(-10);
				File.SetLastWriteTimeUtc(source, past);
				var olderIco = past.AddMinutes(5);
				File.SetLastWriteTimeUtc(icoPath, olderIco);
				var baseline = File.GetLastWriteTimeUtc(icoPath);
				File.Delete(inputsFile[0]);
				Assert.False(File.Exists(inputsFile[0]));
				LogMessageEvents.Clear();

				var second = GetAppIconTask(platform, inputsFile, Items());
				Assert.True(second.Execute(), LogErrorEvents.FirstOrDefault()?.Message);

				Assert.True(File.GetLastWriteTimeUtc(icoPath) > baseline);
				Assert.DoesNotContain(LogMessageEvents, m => m.Message.Contains("Skipping ", StringComparison.OrdinalIgnoreCase) && m.Message.Contains(icoPath, StringComparison.OrdinalIgnoreCase));
			}
		}

		[Collection(TargetPlatformCollection.Name)]
		public class ExecuteForAny : ExecuteForApp
		{
			[Theory]
			[InlineData("image.svg", "100,100", true)]
			[InlineData("image.png", "100,100", true)]
			[InlineData("image.jpg", "100,100", true)]
			[InlineData("image.svg", "100;100", true)]
			[InlineData("image.png", "100;100", true)]
			[InlineData("image.jpg", "100;100", true)]
			[InlineData("image.svg", null, true)]
			[InlineData("image.png", null, false)]
			[InlineData("image.jpg", null, false)]
			public void ShouldResize(string filename, string baseSize, bool resize)
			{
				Directory.CreateDirectory(DestinationDirectory);
				var path = Path.Combine(DestinationDirectory, filename);
				File.WriteAllText(path, contents: "");
				var item = new TaskItem(path);
				if (!string.IsNullOrEmpty(baseSize))
				{
					item.SetMetadata("BaseSize", baseSize);
				}
				var size = ResizeImageInfo.Parse(item);
				Assert.Equal(resize, size.Resize);
			}
		}
	}
}
