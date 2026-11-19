using System;
using Bonsai.Design;

namespace Bonsai.ClaudeCode
{
    /// <summary>
    /// Follows the color theme of the workflow editor and reports whether it is dark, now and
    /// whenever it changes.
    /// </summary>
    /// <remarks>
    /// This is the only type that holds a reference to <see cref="IEditorThemeService"/>, and
    /// <see cref="ClaudeCodePlugin"/> creates it from a single guarded method, so editors built
    /// before the service existed fail to load it in one known place.
    /// </remarks>
    sealed class EditorThemeTracker : IDisposable
    {
        readonly IEditorThemeService themeService;
        readonly Action<bool> themeChanged;

        /// <summary>
        /// Initializes a new instance of the <see cref="EditorThemeTracker"/> class and reports
        /// the current theme right away.
        /// </summary>
        /// <param name="themeService">The editor theme service.</param>
        /// <param name="themeChanged">
        /// The action called with <see langword="true"/> when the editor theme is dark, and
        /// <see langword="false"/> when it is light.
        /// </param>
        public EditorThemeTracker(IEditorThemeService themeService, Action<bool> themeChanged)
        {
            this.themeService = themeService ?? throw new ArgumentNullException(nameof(themeService));
            this.themeChanged = themeChanged ?? throw new ArgumentNullException(nameof(themeChanged));
            themeService.ThemeChanged += themeService_ThemeChanged;
            OnThemeChanged();
        }

        void OnThemeChanged()
        {
            themeChanged(themeService.ActiveTheme == EditorColorTheme.Dark);
        }

        void themeService_ThemeChanged(object sender, EventArgs e)
        {
            OnThemeChanged();
        }

        /// <summary>
        /// Stops following the editor theme.
        /// </summary>
        public void Dispose()
        {
            themeService.ThemeChanged -= themeService_ThemeChanged;
        }
    }
}
