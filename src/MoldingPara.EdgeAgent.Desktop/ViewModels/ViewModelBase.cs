using CommunityToolkit.Mvvm.ComponentModel;

namespace MoldingPara.EdgeAgent.Desktop.ViewModels;

/// <summary>
/// 所有视图模型（ViewModel）的抽象基类。
/// 继承自 CommunityToolkit.Mvvm 的 ObservableObject，
/// 提供 INotifyPropertyChanged 接口的实现，使属性变更能自动通知界面刷新。
/// 项目中所有 ViewModel 都应继承此类，以便统一基础行为，
/// 并配合 ViewLocator 实现 ViewModel → View 的自动绑定。
/// </summary>
public abstract class ViewModelBase : ObservableObject
{
}
