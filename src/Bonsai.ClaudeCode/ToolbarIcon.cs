using System;
using System.Drawing;

namespace Bonsai.ClaudeCode
{
    /// <summary>
    /// The image the plugin puts on its editor toolbar button.
    /// </summary>
    /// <remarks>
    /// The image is embedded in the assembly, the way the editor embeds its own toolbar images,
    /// and is a 16 by 16 pixel bitmap with an alpha channel, which is what the editor toolbar
    /// images are. It is drawn in dark grey for the light toolbar alone, because the editor dark
    /// renderer inverts every toolbar image it draws, so one image serves both themes and nothing
    /// here has to follow the theme.
    /// </remarks>
    static class ToolbarIcon
    {
        const string ResourceName = "Bonsai.ClaudeCode.ClaudeCodeToolbarImage.png";

        /// <summary>
        /// Creates the toolbar image. The caller owns the image and disposes it once the button
        /// it was given to has been removed.
        /// </summary>
        /// <returns>The image of the toolbar button.</returns>
        public static Image Create()
        {
            var assembly = typeof(ToolbarIcon).Assembly;
            using (var stream = assembly.GetManifestResourceStream(ResourceName))
            {
                if (stream == null)
                {
                    throw new InvalidOperationException(
                        "The toolbar button image is missing from the plugin assembly.");
                }

                // A bitmap read from a stream keeps that stream open for as long as it lives, so
                // the pixels are copied into a bitmap of their own and the stream is closed here.
                using (var source = new Bitmap(stream))
                {
                    return new Bitmap(source);
                }
            }
        }
    }
}
