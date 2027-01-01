#pragma once
#include "ExplorerTargets.h"
namespace MenuForeground {
inline constexpr wchar_t bar[]=L"Microsoft.UI.Xaml.Controls.Primitives.CommandBarFlyoutCommandBar";
inline constexpr wchar_t text[]=L"Microsoft.UI.Xaml.Controls.TextBlock";
inline bool button(const std::wstring& t){return t==L"Microsoft.UI.Xaml.Controls.AppBarButton"||t==L"Microsoft.UI.Xaml.Controls.AppBarToggleButton"||t==L"Microsoft.UI.Xaml.Controls.MenuFlyoutItem"||t==L"Microsoft.UI.Xaml.Controls.MenuFlyoutSubItem"||t==L"Microsoft.UI.Xaml.Controls.ToggleMenuFlyoutItem"||t==L"Microsoft.UI.Xaml.Controls.RadioMenuFlyoutItem";}
struct Origin {uint64_t root{},backdrop{};bool inItem{};};
inline bool IsBackdrop(const ExplorerXamlNode& n){return n.type==L"Microsoft.UI.Xaml.Controls.Grid"&&(n.name==L"PrimaryItemsSystemBackdropRoot"||n.name==L"OverflowPopupSystemBackdropRoot");}
inline Origin Find(const ExplorerTargets& tree,uint64_t h){
    Origin result{};
    for(int depth=0;h&&depth<24;++depth){
        auto it=tree.nodes.find(h);if(it==tree.nodes.end())break;
        const auto& n=it->second;
        if(n.type==bar){result.root=h;return result;}
        if(IsBackdrop(n)&&!result.backdrop)result.backdrop=h;
        if(button(n.type))result.inItem=true;
        h=n.parent;
    }
    return {};
}
inline bool White(unsigned a,unsigned r,unsigned g,unsigned b,double opacity){
    // Each sRGB channel >=238 (linear >=.855); reject gradients, translucent or unknown paint.
    return a==255&&r>=238&&g>=238&&b>=238&&opacity==1.0;
}
inline bool UseToneMap(bool verifiedWhite,bool darkApps,bool knownDark){
    return !knownDark&&(verifiedWhite||darkApps);
}
template<class Read> bool Eligible(const ExplorerTargets& tree,uint64_t backdrop,bool suppress,Read read){
    const auto candidate=tree.nodes.find(backdrop);
    if(suppress||candidate==tree.nodes.end()||candidate->second.type!=L"Microsoft.UI.Xaml.Controls.Grid"||
       (candidate->second.name!=L"PrimaryItemsSystemBackdropRoot"&&candidate->second.name!=L"OverflowPopupSystemBackdropRoot"))return false;
    const auto owner=Find(tree,backdrop).root;if(!owner)return false;
    // The full popup is not known if the visual tree is excessive or labels are missing.
    // Read only relevant text-block Foreground and reject any unsupported label inside the owner.
    if(tree.nodes.size()>4096)return false;
    unsigned count=0;
    bool complete=true;
    for(const auto& [h,n]:tree.nodes)if(n.type==text){
        const auto scope=Find(tree,h);if(scope.root!=owner)continue;
        if(!scope.backdrop){complete=false;continue;}
        if(scope.backdrop!=backdrop)continue;
        if(++count>48)return false;
        // Continue after an unknown label to detect dark text before theme fallback.
        if(!read(h)||!scope.inItem)complete=false;
    }
    return complete&&count!=0;
}
}
