using System;
using System.Collections.Generic;
using AndroidDeviceExplorer.Core.Projects;
using Microsoft.VisualStudio;
using Microsoft.VisualStudio.Shell;
using Microsoft.VisualStudio.Shell.Interop;

namespace AndroidDeviceExplorer.Vsix;

/// <summary>
/// Knows whether a loaded project targets Android. More exact than the UI context rule, which also accepts
/// a MAUI project without an Android target.
/// </summary>
internal sealed class AndroidProjectWatcher : IVsSolutionEvents, IDisposable
{
    private readonly IVsSolution _solution;
    private readonly UIContext _context;
    private readonly uint _cookie;

    public AndroidProjectWatcher(IVsSolution solution, UIContext context)
    {
        ThreadHelper.ThrowIfNotOnUIThread();
        _solution = solution;
        _context = context;
        ErrorHandler.ThrowOnFailure(solution.AdviseSolutionEvents(this, out _cookie));
        context.UIContextChanged += OnContextChanged;
        HasAndroidProject = Scan(except: null);
    }

    public event Action? Changed;

    public bool HasAndroidProject { get; private set; }

    public void Dispose()
    {
        ThreadHelper.ThrowIfNotOnUIThread();
        _context.UIContextChanged -= OnContextChanged;
        _solution.UnadviseSolutionEvents(_cookie);
    }

    // The rule becomes true when capabilities are known, which can be after the project opened.
    private void OnContextChanged(object sender, UIContextChangedEventArgs e)
    {
        ThreadHelper.ThrowIfNotOnUIThread();
        Update(Scan(except: null));
    }

    int IVsSolutionEvents.OnAfterOpenProject(IVsHierarchy pHierarchy, int fAdded)
    {
        ThreadHelper.ThrowIfNotOnUIThread();
        Update(Scan(except: null));
        return VSConstants.S_OK;
    }

    int IVsSolutionEvents.OnBeforeCloseProject(IVsHierarchy pHierarchy, int fRemoved)
    {
        ThreadHelper.ThrowIfNotOnUIThread();
        Update(Scan(except: pHierarchy));
        return VSConstants.S_OK;
    }

    int IVsSolutionEvents.OnAfterCloseSolution(object pUnkReserved)
    {
        ThreadHelper.ThrowIfNotOnUIThread();
        Update(false);
        return VSConstants.S_OK;
    }

    int IVsSolutionEvents.OnQueryCloseProject(IVsHierarchy pHierarchy, int fRemoving, ref int pfCancel) => VSConstants.S_OK;

    int IVsSolutionEvents.OnAfterLoadProject(IVsHierarchy pStubHierarchy, IVsHierarchy pRealHierarchy) => VSConstants.S_OK;

    int IVsSolutionEvents.OnQueryUnloadProject(IVsHierarchy pRealHierarchy, ref int pfCancel) => VSConstants.S_OK;

    int IVsSolutionEvents.OnBeforeUnloadProject(IVsHierarchy pRealHierarchy, IVsHierarchy pStubHierarchy) => VSConstants.S_OK;

    int IVsSolutionEvents.OnAfterOpenSolution(object pUnkReserved, int fNewSolution) => VSConstants.S_OK;

    int IVsSolutionEvents.OnQueryCloseSolution(object pUnkReserved, ref int pfCancel) => VSConstants.S_OK;

    int IVsSolutionEvents.OnBeforeCloseSolution(object pUnkReserved) => VSConstants.S_OK;

    private void Update(bool hasAndroidProject)
    {
        if (HasAndroidProject != hasAndroidProject)
        {
            HasAndroidProject = hasAndroidProject;
            Changed?.Invoke();
        }
    }

    private bool Scan(IVsHierarchy? except)
    {
        ThreadHelper.ThrowIfNotOnUIThread();
        var all = Guid.Empty;
        if (ErrorHandler.Failed(_solution.GetProjectEnum((uint)__VSENUMPROJFLAGS.EPF_LOADEDINSOLUTION, ref all, out var projects)))
        {
            return false;
        }

        var next = new IVsHierarchy[1];
        while (projects.Next(1, next, out var fetched) == VSConstants.S_OK && fetched == 1)
        {
            if (!ReferenceEquals(next[0], except) && TargetsAndroid(next[0]))
            {
                return true;
            }
        }

        return false;
    }

    private static bool TargetsAndroid(IVsHierarchy project)
    {
        ThreadHelper.ThrowIfNotOnUIThread();
        return project.IsCapabilityMatch("Android")
            || (project.IsCapabilityMatch("Maui")
                && (AndroidTarget.IsIn(GetProperty(project, "TargetFrameworks"))
                    || AndroidTarget.IsIn(GetProperty(project, "TargetFramework"))));
    }

    private static string? GetProperty(IVsHierarchy project, string name)
    {
        ThreadHelper.ThrowIfNotOnUIThread();
        return project is IVsBuildPropertyStorage storage
            && ErrorHandler.Succeeded(storage.GetPropertyValue(
                name, string.Empty, (uint)_PersistStorageType.PST_PROJECT_FILE, out var value))
                ? value
                : null;
    }
}
