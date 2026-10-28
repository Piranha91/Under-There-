using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using SkyRender;
using SkyRender.Character;
using SkyRender.Offscreen;
using SkyRender.Character.Offscreen;
using OpenTK.Graphics.OpenGL4;
using OpenTK.Wpf;

namespace UnderThere.UI.Preview
{
    /// <summary>
    /// The GL viewport hosting <see cref="VM_SetPreview.Viewer"/>. A trimmed port of NPC Plugin
    /// Chooser 2's UC_InternalMugshotPreview running permanently in its "full-body orbit" mode:
    /// mesh-aware whole-model framing on each NPC change, free mouse orbit / pan / zoom, a private
    /// 4x MSAA framebuffer (GLWpfControl exposes no MSAA setting), and dead-context recovery for
    /// when WPF recreates this control on page navigation while the viewer VM lives on.
    /// </summary>
    public partial class UC_SetPreview : UserControl
    {
        private VM_SetPreview? _vm;
        private VM_CharacterViewer? _viewer;
        private bool _glStarted;
        private bool _firstRenderProcessed;
        private GlContextPinningMarshaller? _pinningMarshaller;

        private int _msaaFbo = -1;
        private int _msaaColorRbo = -1;
        private int _msaaDepthRbo = -1;
        private (int W, int H) _msaaSize = (0, 0);
        private const int MsaaSamples = 4;

        public UC_SetPreview()
        {
            InitializeComponent();
            DataContextChanged += OnDataContextChanged;
            Loaded += (_, _) => TryStartGl();
            GlControl.SizeChanged += (_, _) => TryStartGl();

            GlControl.MouseDown += GlControl_MouseDown;
            GlControl.MouseMove += GlControl_MouseMove;
            GlControl.MouseUp += GlControl_MouseUp;
            GlControl.MouseWheel += GlControl_MouseWheel;

            Unloaded += (_, _) =>
            {
                if (_viewer != null)
                {
                    _viewer.SceneCommitted -= OnSceneCommitted;
                }
            };
        }

        private void OnDataContextChanged(object sender, DependencyPropertyChangedEventArgs e)
        {
            if (_viewer != null)
            {
                _viewer.SceneCommitted -= OnSceneCommitted;
            }

            _vm = DataContext as VM_SetPreview;
            _viewer = _vm?.Viewer;
            InstallContextPinningMarshaller();

            if (_viewer != null)
            {
                // SceneCommitted is the only reliable signal that Renderer.Meshes is populated,
                // which MeshAwareCameraFitter needs - LoadAsync returns before the upload.
                _viewer.SceneCommitted += OnSceneCommitted;
            }
            TryStartGl();
        }

        private void OnSceneCommitted()
        {
            void Handle()
            {
                if (_vm == null) return;
                // Only reframe when the previewed NPC changed; ordinary set-edit reloads keep
                // whatever orbit the user has dialed in.
                if (!_vm.PendingReframe) return;
                if (ApplyFullBodyFraming())
                {
                    _vm.PendingReframe = false;
                }
            }
            if (Dispatcher.CheckAccess()) Handle();
            else Dispatcher.BeginInvoke(new Action(Handle));
        }

        /// <summary>Frames the whole loaded model (front-facing, level pitch); the user orbits
        /// and zooms from there. Returns false when the scene isn't ready yet.</summary>
        private bool ApplyFullBodyFraming()
        {
            if (_viewer == null || !_viewer.IsSceneReady) return false;

            var framing = new CameraFraming.MeshAware(
                new List<FramingShape>
                {
                    new() { Selector = FramingShapeSelector.AllLoaded.Instance },
                },
                FrameTopFraction: 0.97f,
                FrameBottomFraction: 0.03f,
                // 180 = the model's front: Skyrim NPCs stand at the origin facing -Z.
                Yaw: 180f,
                Pitch: 0f);

            int w = Math.Max(1, (int)GlControl.ActualWidth);
            int h = Math.Max(1, (int)GlControl.ActualHeight);
            try
            {
                MeshAwareCameraFitter.ApplyTo(_viewer, framing, w, h);
                return true;
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine("UC_SetPreview: full-body framing failed: " + ex.Message);
                return false;
            }
        }

        // ── Mouse: free orbit / pan / zoom, plus light-gizmo picking ────────────────────

        private void GlControl_MouseDown(object sender, MouseButtonEventArgs e)
        {
            if (_viewer == null) return;
            var pos = e.GetPosition(GlControl);

            // Light-arrow picking (the lighting panel's gizmos): DPI-scale because the GL
            // viewport is in physical pixels while pos is in WPF DIPs.
            if (e.ChangedButton == MouseButton.Left && _viewer.ShowLightControls)
            {
                var source = PresentationSource.FromVisual(GlControl);
                double dpiX = source?.CompositionTarget?.TransformToDevice.M11 ?? 1.0;
                double dpiY = source?.CompositionTarget?.TransformToDevice.M22 ?? 1.0;
                int w = (int)(GlControl.ActualWidth * dpiX);
                int h = (int)(GlControl.ActualHeight * dpiY);
                int hit = _viewer.HitTestLightArrow(
                    (float)(pos.X * dpiX), (float)(pos.Y * dpiY), w, h);
                if (hit > 0)
                {
                    _viewer.SelectedLightIndex = hit;
                    e.Handled = true;
                    return;
                }
            }

            _viewer.Camera.OnMouseDown((float)pos.X, (float)pos.Y,
                e.LeftButton == MouseButtonState.Pressed,
                middleButton: e.MiddleButton == MouseButtonState.Pressed);
            GlControl.CaptureMouse();
        }

        private void GlControl_MouseMove(object sender, MouseEventArgs e)
        {
            if (_viewer == null) return;
            var pos = e.GetPosition(GlControl);
            _viewer.Camera.OnMouseMove((float)pos.X, (float)pos.Y);
        }

        private void GlControl_MouseUp(object sender, MouseButtonEventArgs e)
        {
            if (_viewer == null) return;
            _viewer.Camera.OnMouseUp();
            GlControl.ReleaseMouseCapture();
        }

        private void GlControl_MouseWheel(object sender, MouseWheelEventArgs e)
        {
            if (_viewer == null) return;
            _viewer.Camera.OnMouseWheel(e.Delta);
            // Keep the zoom from also scrolling any ancestor ScrollViewer.
            e.Handled = true;
        }

        // ── GL lifecycle ────────────────────────────────────────────────────────────────

        private void TryStartGl()
        {
            if (_glStarted) return;
            if (!IsLoaded) return;
            if (GlControl.ActualWidth <= 0 || GlControl.ActualHeight <= 0) return;

            var settings = new GLWpfControlSettings
            {
                MajorVersion = 3,
                MinorVersion = 3,
                RenderContinuously = true
            };
            GlControl.Start(settings);
            _glStarted = true;
            InstallContextPinningMarshaller();

            // GLWpfControl bug workaround: a visibility toggle forces its
            // CompositionTarget.Rendering subscription to register.
            GlControl.Visibility = Visibility.Collapsed;
            GlControl.Visibility = Visibility.Visible;
        }

        /// <summary>Points the viewer's marshaller at THIS control's GL context so GL work issued
        /// between render callbacks (deletes on re-apply, etc.) lands in the context that owns the
        /// objects. Re-installed when either the control's GL or the bound VM changes - the VM is
        /// cached on VM_Main and outlives every page-navigation-recreated control.</summary>
        private void InstallContextPinningMarshaller()
        {
            if (_viewer == null || !_glStarted) return;
            _viewer.RenderThreadMarshaller =
                _pinningMarshaller ??= new GlContextPinningMarshaller(GlControl);
        }

        private void GlControl_OnRender(TimeSpan delta)
        {
            if (_viewer == null) return;

            // Dead-context detection: WPF recreated this control (user navigated away from the
            // Sets page and back) while the cached VM still holds GL IDs minted by the old
            // context. Drop them without issuing deletes and let the VM re-fire its last load
            // (it raises GlContextReset, which VM_SetPreview turns into a reload).
            if (!_firstRenderProcessed && _viewer.IsGlInitialized)
            {
                _viewer.HandleGlContextLoss();
                _msaaFbo = -1;
                _msaaColorRbo = -1;
                _msaaDepthRbo = -1;
                _msaaSize = (0, 0);
            }

            if (!_viewer.IsGlInitialized)
            {
                try
                {
                    _viewer.InitializeGl(ModuleResourceLocator.ShaderDirectory);
                }
                catch (Exception ex)
                {
                    System.Diagnostics.Debug.WriteLine("UC_SetPreview: InitializeGl failed: " + ex.Message);
                    return;
                }
            }

            _firstRenderProcessed = true;
            _viewer.ProcessPendingScene();

            var src = PresentationSource.FromVisual(GlControl);
            double scaleX = src?.CompositionTarget?.TransformToDevice.M11 ?? 1.0;
            double scaleY = src?.CompositionTarget?.TransformToDevice.M22 ?? 1.0;
            int w = Math.Max(1, (int)(GlControl.ActualWidth * scaleX));
            int h = Math.Max(1, (int)(GlControl.ActualHeight * scaleY));

            GL.GetInteger(GetPName.DrawFramebufferBinding, out int gwpfFbo);
            try
            {
                EnsureMsaaFbo(w, h);
                if (_msaaFbo > 0)
                {
                    GL.BindFramebuffer(FramebufferTarget.Framebuffer, _msaaFbo);
                    GL.Enable(EnableCap.Multisample);
                    _viewer.Renderer.Render(_viewer.Camera, w, h);

                    GL.BindFramebuffer(FramebufferTarget.ReadFramebuffer, _msaaFbo);
                    GL.BindFramebuffer(FramebufferTarget.DrawFramebuffer, gwpfFbo);
                    GL.BlitFramebuffer(0, 0, w, h, 0, 0, w, h,
                        ClearBufferMask.ColorBufferBit, BlitFramebufferFilter.Nearest);
                }
                else
                {
                    // MSAA FBO failed on this driver/size; render aliased rather than nothing.
                    _viewer.Renderer.Render(_viewer.Camera, w, h);
                }
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine("UC_SetPreview: render failed: " + ex.Message);
            }
            finally
            {
                GL.BindFramebuffer(FramebufferTarget.Framebuffer, gwpfFbo);
            }
        }

        private void EnsureMsaaFbo(int width, int height)
        {
            if (_msaaFbo != -1 && _msaaSize == (width, height)) return;

            DestroyMsaaFbo();

            _msaaFbo = GL.GenFramebuffer();
            GL.BindFramebuffer(FramebufferTarget.Framebuffer, _msaaFbo);

            _msaaColorRbo = GL.GenRenderbuffer();
            GL.BindRenderbuffer(RenderbufferTarget.Renderbuffer, _msaaColorRbo);
            GL.RenderbufferStorageMultisample(RenderbufferTarget.Renderbuffer,
                MsaaSamples, RenderbufferStorage.Rgba8, width, height);
            GL.FramebufferRenderbuffer(FramebufferTarget.Framebuffer,
                FramebufferAttachment.ColorAttachment0,
                RenderbufferTarget.Renderbuffer, _msaaColorRbo);

            _msaaDepthRbo = GL.GenRenderbuffer();
            GL.BindRenderbuffer(RenderbufferTarget.Renderbuffer, _msaaDepthRbo);
            GL.RenderbufferStorageMultisample(RenderbufferTarget.Renderbuffer,
                MsaaSamples, RenderbufferStorage.Depth24Stencil8, width, height);
            GL.FramebufferRenderbuffer(FramebufferTarget.Framebuffer,
                FramebufferAttachment.DepthStencilAttachment,
                RenderbufferTarget.Renderbuffer, _msaaDepthRbo);

            var status = GL.CheckFramebufferStatus(FramebufferTarget.Framebuffer);
            if (status != FramebufferErrorCode.FramebufferComplete)
            {
                System.Diagnostics.Debug.WriteLine(
                    "UC_SetPreview: MSAA FBO incomplete: " + status + "; falling back to direct render.");
                DestroyMsaaFbo();
                return;
            }

            _msaaSize = (width, height);
        }

        private void DestroyMsaaFbo()
        {
            if (_msaaDepthRbo != -1) { GL.DeleteRenderbuffer(_msaaDepthRbo); _msaaDepthRbo = -1; }
            if (_msaaColorRbo != -1) { GL.DeleteRenderbuffer(_msaaColorRbo); _msaaColorRbo = -1; }
            if (_msaaFbo != -1) { GL.DeleteFramebuffer(_msaaFbo); _msaaFbo = -1; }
            _msaaSize = (0, 0);
        }
    }
}
