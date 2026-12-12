using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Runtime.CompilerServices;

namespace PBZTrainer.Models
{
    /// <summary>界面上的单张功能卡片状态。</summary>
    public sealed class FeatureVm : INotifyPropertyChanged
    {
        private bool _isEnabled;
        private bool? _desiredEnabled;
        private string _restoreFailure = "";
        private string _valueText;
        private string _valueDraft;
        private string _hotkey = "";
        private bool _isFavorite;
        private bool _isBusy;
        private bool? _pendingToggle;
        private bool _isSupported = true;
        private string _reason = "";
        private bool _suspended;
        private bool _applied = true;
        private string _extraNote = "";

        public FeatureVm(FeatureInfo info)
        {
            Info = info;
            _valueDraft = _valueText = info.DefaultValue;
        }

        public FeatureInfo Info { get; }
        public string Id => Info.Id;
        public string Title => Info.Title;
        public string Page => Info.Page;
        public string Description => Info.Description;
        public bool HasValue => Info.HasValue;
        public bool HasToggle => Info.HasToggle;
        public bool IsAction => Info.IsAction;

        /// <summary>卡片右下角按钮文案：执行型显示「应用」，开关型显示已绑定的热键（没绑就是「设置快捷键」）。</summary>
        public string CardActionText => IsAction
            ? (HasHotkey ? "应用 · " + Hotkey : "应用")
            : HotkeyText;

        public string CardActionTip => IsAction
            ? "立即执行一次"
            : (HasHotkey ? "已绑定 " + Hotkey + "，点这里改绑或清除" : "为这项功能绑定全局热键（游戏内也生效）");

        public bool IsEnabled
        {
            get => _isEnabled;
            set
            {
                if (_isEnabled != value)
                {
                    _isEnabled = value;
                    Raise();
                    Raise(nameof(ToggleChecked));
                    Raise(nameof(StateText));
                    Raise(nameof(ShowNotApplied));
                    Raise(nameof(Tooltip));
                }
            }
        }

        // null 表示这个功能没有待恢复的用户偏好。轮询只更新 IsEnabled。
        public bool? DesiredEnabled
        {
            get => _desiredEnabled;
            set { if (_desiredEnabled != value) { _desiredEnabled = value; Raise(); } }
        }

        public string RestoreFailure
        {
            get => _restoreFailure;
            set
            {
                if (_restoreFailure == value) return;
                _restoreFailure = value;
                Raise();
                Raise(nameof(StateText));
            }
        }

        /// <summary>等待期间显示请求目标，IsEnabled 保留已确认状态。</summary>
        public bool ToggleChecked
        {
            get => _pendingToggle ?? IsEnabled;
            set
            {
                if (HasToggle && CanApply && value != IsEnabled) ToggleRequested?.Invoke(value);
            }
        }

        public event Action<bool> ToggleRequested;

        public string ValueText
        {
            get => _valueText;
            set => ValueDraft = value;
        }

        // 编辑时保留未完成的输入，仅将有效数值交给保存逻辑。
        public string ValueDraft
        {
            get => _valueDraft;
            set
            {
                if (_valueDraft == value) return;
                _valueDraft = value;
                if (NumericInput.TryParse(value, out _) && _valueText != value)
                {
                    _valueText = value;
                    Raise(nameof(ValueText));
                }
                Raise();
                Raise(nameof(HasValueError));
                Raise(nameof(CanApply));
                Raise(nameof(CanUseCardAction));
            }
        }

        public bool HasValueError => HasValue && !NumericInput.TryParse(_valueDraft, out _);
        public bool CanApply => !IsBusy && IsSupported && !HasValueError;
        public bool CanUseCardAction => IsAction ? CanApply : CanInteract;
        public double NumericValue => NumericInput.TryParse(HasValue ? _valueDraft : _valueText, out var value)
            ? value : throw new FormatException(NumericInput.ErrorMessage);

        public string Hotkey
        {
            get => _hotkey;
            set { if (_hotkey != value) { _hotkey = value ?? ""; Raise(); Raise(nameof(HotkeyText)); Raise(nameof(HasHotkey)); } }
        }

        public string HotkeyText => string.IsNullOrEmpty(_hotkey) ? "设置快捷键" : _hotkey;
        public bool HasHotkey => !string.IsNullOrEmpty(_hotkey);

        public bool IsFavorite
        {
            get => _isFavorite;
            set { if (_isFavorite != value) { _isFavorite = value; Raise(); Raise(nameof(FavoriteGlyph)); } }
        }

        public string FavoriteGlyph => _isFavorite ? "★" : "☆";

        public bool IsBusy => _isBusy;
        public bool CanInteract => !_isBusy;

        public void SetApplyState(bool busy, bool? toggleTarget = null)
        {
            _isBusy = busy;
            _pendingToggle = toggleTarget;
            Raise(nameof(IsBusy));
            Raise(nameof(CanInteract));
            Raise(nameof(CanApply));
            Raise(nameof(CanUseCardAction));
            Raise(nameof(ToggleChecked));
            Raise(nameof(StateText));
            Raise(nameof(ShowNotApplied));
        }

        public bool IsSupported
        {
            get => _isSupported;
            set
            {
                if (_isSupported != value)
                {
                    _isSupported = value;
                    Raise();
                    Raise(nameof(StateText));
                    Raise(nameof(IsUnsupported));
                    Raise(nameof(CanApply));
                    Raise(nameof(CanUseCardAction));
                    Raise(nameof(Tooltip));
                }
            }
        }

        public bool IsUnsupported => !_isSupported;

        /// <summary>桥接回报「已真正写进游戏」。enabled 但 applied=false 表示开关开了却没生效。</summary>
        public bool IsApplied
        {
            get => _applied;
            set
            {
                if (_applied != value)
                {
                    _applied = value;
                    Raise();
                    Raise(nameof(StateText));
                    Raise(nameof(ShowNotApplied));
                }
            }
        }

        /// <summary>额外说明（例如「闪避只能普通闪避，红光不可躲」这类桥接限制）。</summary>
        public string ExtraNote
        {
            get => _extraNote;
            set
            {
                if (_extraNote != value)
                {
                    _extraNote = value ?? "";
                    Raise();
                    Raise(nameof(Tooltip));
                    Raise(nameof(HasExtraNote));
                }
            }
        }

        public bool HasExtraNote => !string.IsNullOrEmpty(_extraNote);

        /// <summary>卡片上是否显示「未生效」提示。</summary>
        public bool ShowNotApplied => !IsBusy && _isEnabled && !_applied && !IsAction;
        public bool IsSuspended { get => _suspended; set { if (_suspended != value) { _suspended = value; Raise(); } } }

        public string Reason
        {
            get => _reason;
            set
            {
                if (_reason != value)
                {
                    _reason = value ?? "";
                    Raise();
                    Raise(nameof(StateText));
                    Raise(nameof(Tooltip));
                }
            }
        }

        /// <summary>卡片右上角状态文字。</summary>
        public string StateText
        {
            get
            {
                if (IsBusy) return _pendingToggle switch
                {
                    true => "正在开启…",
                    false => "正在关闭…",
                    null => "正在应用…"
                };
                if (!string.IsNullOrEmpty(RestoreFailure)) return "恢复未完成";
                if (!_isSupported) return string.IsNullOrEmpty(_reason) ? "不支持" : _reason;
                if (IsAction) return _isEnabled ? "已执行" : "";
                if (!_isEnabled) return "已关闭";
                if (!_applied) return string.IsNullOrEmpty(_reason) ? "已开启 · 未生效" : "未生效：" + _reason;
                return "已开启";
            }
        }

        /// <summary>鼠标悬停时的完整说明（含游戏侧回报的原因）。</summary>
        public string Tooltip
        {
            get
            {
                var parts = new List<string> { Title };
                if (!string.IsNullOrWhiteSpace(Description)) parts.Add(Description);
                if (!string.IsNullOrEmpty(_extraNote)) parts.Add(_extraNote);
                if (!IsSupported) parts.Add("当前版本不支持该功能");
                else if (!_applied && _isEnabled) parts.Add("已写入但未生效" + (string.IsNullOrEmpty(_reason) ? "（该功能可能未适配当前游戏版本）" : "：" + _reason));
                else if (IsSuspended) parts.Add("已挂起（切换场景后会自动恢复）");
                return string.Join("\n", parts);
            }
        }

        public event PropertyChangedEventHandler PropertyChanged;

        private void Raise([CallerMemberName] string name = null)
            => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    }
}
