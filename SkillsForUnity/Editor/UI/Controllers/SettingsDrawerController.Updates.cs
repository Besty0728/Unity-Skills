using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.UIElements;
using UnityEditor;


namespace UnitySkills
{
    public partial class SettingsDrawerController
    {
        // ===== Package update check (two-step: check first, then update on a second click) =====

        private string UpdateCheckTargetText => _updateCheckTargetKey != null
            ? SkillsLocalization.Get(_updateCheckTargetKey)
            : _updateCheckTargetLiteral ?? string.Empty;

        private void OnUpdateCheckClicked()
        {
            switch (_updateCheckState)
            {
                case UpdateCheckState.Idle:
                    BeginUpdateCheck();
                    break;
                case UpdateCheckState.Ready:
                    StartSelfUpdate();
                    break;
                // Checking / Updating: the button is disabled, so clicks should not arrive here.
            }
        }

        private void BeginUpdateCheck()
        {
            _updateCheckKind = PackageManagerHelper.DetectSelfInstallKind();
            if (_updateCheckKind == PackageManagerHelper.SelfInstallKind.Unsupported)
            {
                SetUpdateCheckStatus("update_check_unsupported");
                return;
            }

            _updateCheckState = UpdateCheckState.Checking;
            _updateCheckBtn?.SetEnabled(false);
            SetUpdateCheckStatus("update_check_checking");
            if (_updateCheckKind != PackageManagerHelper.SelfInstallKind.Local)
            {
                _updateModeHintKey = null;
                ApplyUpdateModeHint();
            }

            if (_updateCheckKind == PackageManagerHelper.SelfInstallKind.Beta)
            {
                VersionCheckService.FetchBetaHeadSha(OnBetaHeadFetched);
            }
            else if (_updateCheckKind == PackageManagerHelper.SelfInstallKind.Local)
            {
                // A beta clone fast-forwards branch commits; main and detached-tag clones check against
                // releases/latest and update by official release tag, while archives compare release numbers.
                LocalSelfUpdateService.Check(OnLocalCheckCompleted);
            }
            else
            {
                VersionCheckService.CheckCompleted += OnStableCheckCompleted;
                VersionCheckService.StartCheck(force: true);
            }
        }

        private void OnStableCheckCompleted()
        {
            VersionCheckService.CheckCompleted -= OnStableCheckCompleted;
            if (_updateCheckState != UpdateCheckState.Checking) return;

            switch (VersionCheckService.EvaluateManualCheck(
                VersionCheckService.LastCheckSucceeded,
                VersionCheckService.LatestRelease,
                SkillsLogger.Version,
                out var newerVersion))
            {
                case VersionCheckService.CheckVerdict.Failed:
                    EnterIdleState("update_check_failed_fmt", argKey: "update_check_reason_network");
                    break;
                case VersionCheckService.CheckVerdict.UpdateAvailable:
                    // Manual checks ignore the dismissed banner version on purpose.
                    _updateCheckVersion = newerVersion;
                    EnterReadyState(null, "v" + newerVersion);
                    break;
                default:
                    EnterIdleState("update_check_latest");
                    break;
            }
        }

        private void OnLocalCheckCompleted(LocalUpdateResult result)
        {
            if (_updateCheckState != UpdateCheckState.Checking) return;

            SetUpdateModeHint(result.Probe);
            switch (result.Outcome)
            {
                case LocalUpdateOutcome.UpdateAvailable:
                    // Git targets are language-neutral literals ("beta @ 1a2b3c4", "v2.9.0"); beta fast-forwards
                    // commits and ignores the version.
                    _updateCheckVersion = null;
                    EnterReadyState(null, result.TargetLabel);
                    break;
                case LocalUpdateOutcome.AlreadyUpToDate:
                    EnterIdleState("update_check_latest");
                    break;
                case LocalUpdateOutcome.ReleaseCheckRequired:
                    VersionCheckService.CheckCompleted += OnStableCheckCompleted;
                    VersionCheckService.StartCheck(force: true);
                    break;
                default:
                    // Checking only reports; the dialogs belong to an actual update attempt.
                    EnterIdleState("update_check_failed_fmt", argKey: SelfUpdateFeedback.ReasonKey(result.Outcome));
                    break;
            }
        }

        private void OnLocalUpdateCompleted(LocalUpdateResult result)
        {
            if (_updateCheckState != UpdateCheckState.Updating) return;

            if (result.Probe != null) SetUpdateModeHint(result.Probe);
            switch (result.Outcome)
            {
                case LocalUpdateOutcome.Updated:
                    // The package change triggers a domain reload that tears this UI down anyway.
                    SetUpdateCheckStatus(SelfUpdateFeedback.DoneStatusKey(result, out var backupPath), argText: backupPath);
                    break;
                case LocalUpdateOutcome.AlreadyUpToDate:
                    EnterIdleState("update_check_latest");
                    break;
                case LocalUpdateOutcome.Cancelled:
                    EnterIdleState("update_check_cancelled");
                    break;
                default:
                    EnterIdleState("update_check_failed_fmt", argKey: SelfUpdateFeedback.ReasonKey(result.Outcome));
                    SelfUpdateFeedback.ShowRefusalDialog(result);
                    break;
            }
        }

        private void SetUpdateModeHint(LocalUpdateProbe probe)
        {
            _updateModeHintKey = SelfUpdateFeedback.ModeHintKey(probe, out _updateModeHintArg);
            ApplyUpdateModeHint();
        }

        private void ApplyUpdateModeHint()
        {
            if (_updateModeHint == null) return;
            _updateModeHint.SetVisible(_updateModeHintKey != null);
            _updateModeHint.text = _updateModeHintKey == null
                ? string.Empty
                : _updateModeHintArg == null
                    ? SkillsLocalization.Get(_updateModeHintKey)
                    : SkillsLocalization.Get(_updateModeHintKey, _updateModeHintArg);
        }

        private void OnBetaHeadFetched(string sha)
        {
            if (_updateCheckState != UpdateCheckState.Checking) return;

            if (sha == null)
            {
                EnterIdleState("update_check_failed_fmt", argKey: "update_check_reason_network");
                return;
            }

            // PackageManager stores the full SHA; tolerate short revisions via prefix match.
            var installed = PackageManagerHelper.GetSelfInstalledRevision();
            var hasUpdate = string.IsNullOrEmpty(installed) ||
                !sha.StartsWith(installed, StringComparison.OrdinalIgnoreCase);
            if (hasUpdate)
            {
                _updateCheckVersion = null;
                EnterReadyState("update_check_beta_target", null);
            }
            else
            {
                EnterIdleState("update_check_latest");
            }
        }

        private void StartSelfUpdate()
        {
            _updateCheckState = UpdateCheckState.Updating;
            _updateCheckBtn?.SetEnabled(false);
            SetUpdateCheckStatus("update_check_updating");

            if (_updateCheckKind == PackageManagerHelper.SelfInstallKind.Local)
            {
                // Local (file:/embedded) installs update on disk -- main and detached-tag clones move to the release
                // tag, beta clones fast-forward commits, and archives swap the folder -- instead of rewriting
                // manifest.json.
                LocalSelfUpdateService.Start(_updateCheckVersion, OnLocalUpdateCompleted);
                return;
            }

            PackageManagerHelper.UpdateSelf(_updateCheckKind, _updateCheckVersion, (success, message) =>
            {
                if (_updateCheckState != UpdateCheckState.Updating) return;
                if (success)
                {
                    // The package swap triggers a domain reload that tears this UI down anyway.
                    SetUpdateCheckStatus("update_check_done");
                }
                else
                {
                    EnterIdleState("update_check_failed_fmt",
                        argKey: ResolveFailureReasonKey(message),
                        argText: message);
                }
            });
        }

        /// <summary>
        /// Maps the failure text from <see cref="PackageManagerHelper"/> to a localization key when it
        /// is one of our own sentinels; returns null when the text is an upstream Package Manager
        /// diagnostic, which is shown verbatim.
        /// </summary>
        private static string ResolveFailureReasonKey(string message)
        {
            if (string.IsNullOrEmpty(message)) return "update_check_reason_unknown";
            if (message == PackageManagerHelper.BusyMessage) return "update_check_reason_busy";
            if (message == PackageManagerHelper.UnknownErrorMessage) return "update_check_reason_unknown";
            return null;
        }

        private void EnterReadyState(string targetKey, string targetLiteral)
        {
            _updateCheckState = UpdateCheckState.Ready;
            _updateCheckTargetKey = targetKey;
            _updateCheckTargetLiteral = targetLiteral;
            SetUpdateCheckStatus("update_check_new_version_fmt");
            ApplyUpdateCheckButtonText();
            _updateCheckBtn?.SetEnabled(true);
        }

        private void EnterIdleState(string statusKey, string argKey = null, string argText = null)
        {
            _updateCheckState = UpdateCheckState.Idle;
            _updateCheckTargetKey = null;
            _updateCheckTargetLiteral = null;
            SetUpdateCheckStatus(statusKey, argKey, argText);
            ApplyUpdateCheckButtonText();
            _updateCheckBtn?.SetEnabled(true);
        }

        private void SetUpdateCheckStatus(string key, string argKey = null, string argText = null)
        {
            _updateCheckStatusKey = key;
            _updateCheckStatusArgKey = argKey;
            _updateCheckStatusArgText = argText;
            ApplyUpdateCheckStatus();
        }

        private void ApplyUpdateCheckStatus()
        {
            if (_updateCheckStatus == null) return;

            if (string.IsNullOrEmpty(_updateCheckStatusKey))
            {
                _updateCheckStatus.text = string.Empty;
                return;
            }

            // The "new version" status carries the update target as its argument, and that target may
            // itself be a localized string, so re-read it here instead of trusting the value captured
            // when the check ran.
            var arg = _updateCheckStatusKey == "update_check_new_version_fmt"
                ? UpdateCheckTargetText
                : (_updateCheckStatusArgKey != null
                    ? SkillsLocalization.Get(_updateCheckStatusArgKey)
                    : _updateCheckStatusArgText);

            _updateCheckStatus.text = arg == null
                ? SkillsLocalization.Get(_updateCheckStatusKey)
                : SkillsLocalization.Get(_updateCheckStatusKey, arg);
        }

        private void ApplyUpdateCheckButtonText()
        {
            if (_updateCheckBtn == null) return;

            // Updating keeps the Ready label (the button is disabled meanwhile).
            _updateCheckBtn.text =
                _updateCheckState == UpdateCheckState.Ready || _updateCheckState == UpdateCheckState.Updating
                    ? SkillsLocalization.Get("update_check_update_now_fmt", UpdateCheckTargetText)
                    : SkillsLocalization.Get("update_check_btn");
        }

        private static SkillsLocalization.Language ParseLanguage(string value) =>
            (SkillsLocalization.Language)Enum.Parse(typeof(SkillsLocalization.Language), value);
    }
}

// Producer:Betsy
