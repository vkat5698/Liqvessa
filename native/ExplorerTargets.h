#pragma once
#include <cstdint>
#include <string>
#include <unordered_map>
#include <unordered_set>

struct ExplorerXamlNode { uint64_t parent; std::wstring type,name; };
struct ExplorerTargets {
    std::unordered_map<uint64_t,ExplorerXamlNode> nodes;
    std::unordered_set<uint64_t> homeRoots,homeAncestors;
    std::unordered_set<uint64_t> headerRoots,headerAncestors;
    void UpdateAncestors(){
        headerRoots.clear();headerAncestors.clear();
        for(const auto& [h,n]:nodes)if(n.type==L"FileExplorerExtensions.FileExplorerTabControl"||n.type==L"FileExplorerExtensions.NavigationBarControl")if(n.parent)headerRoots.insert(n.parent);
        for(auto root:headerRoots){auto found=nodes.find(root);if(found==nodes.end())continue;auto parent=found->second.parent;for(int depth=0;depth<5;++depth){auto ancestor=nodes.find(parent);if(ancestor==nodes.end())break;headerAncestors.insert(parent);parent=ancestor->second.parent;}}
        homeAncestors.clear();
        for(auto root:homeRoots){auto found=nodes.find(root);if(found==nodes.end())continue;auto parent=found->second.parent;
            for(int depth=0;depth<5;++depth){auto ancestor=nodes.find(parent);if(ancestor==nodes.end())break;homeAncestors.insert(parent);parent=ancestor->second.parent;}
        }
    }
    static bool Interactive(const std::wstring& type){
        for(const auto* name:{L"ListViewItem",L"GridViewItem",L"HomeItemPresenter",L"TabViewItem",L"Button",L"TextBox",L"ComboBox",L"Flyout",L"Popup",L"NavigationViewItem"})if(type.find(name)!=std::wstring::npos)return true;
        return false;
    }
    bool HeaderBackground(uint64_t handle)const{
        auto found=nodes.find(handle);if(found==nodes.end())return false;const auto& node=found->second;
        bool background=node.type==L"Microsoft.UI.Xaml.Controls.Grid"||node.type==L"Microsoft.UI.Xaml.Controls.Border"||node.type==L"Microsoft.UI.Xaml.Controls.ScrollViewer"||node.type==L"Microsoft.UI.Xaml.Controls.AutoSuggestBox";
        if(!background)return false;
        bool textBackground=node.type==L"Microsoft.UI.Xaml.Controls.Border"&&(node.name==L"BorderElement"||node.name==L"BackgroundElement");
        auto parent=node.parent;
        for(int depth=0;parent&&depth<28;++depth){if(headerRoots.contains(parent))return true;auto p=nodes.find(parent);if(p==nodes.end())break;
            if(Interactive(p->second.type)&&!(textBackground&&p->second.type.find(L"TextBox")!=std::wstring::npos))return false;parent=p->second.parent;
        }
        return false;
    }
    bool Target(uint64_t handle)const{
        auto found=nodes.find(handle);if(found==nodes.end())return false;const auto& node=found->second;
        if(Interactive(node.type))return false;
        if(headerRoots.contains(handle)||HeaderBackground(handle))return true;
        if(headerAncestors.contains(handle)&&(node.type==L"Microsoft.UI.Xaml.Controls.Grid"||node.type==L"Microsoft.UI.Xaml.Controls.Border"||node.type==L"Microsoft.UI.Xaml.Internal.RootScrollViewer"))return true;
        if(node.type==L"FileExplorerExtensions.FileExplorerTabControl"||node.type==L"FileExplorerExtensions.NavigationBarControl"||node.type==L"FileExplorerExtensions.AddressBarControl")return true;
        if(node.type==L"FileExplorerExtensions.CommandBarControl")return true;
        if(node.name==L"HomeViewControlRoot"||node.name==L"HomeViewRootGrid"||node.name==L"HomeListView")return true;
        if(homeAncestors.contains(handle)&&(node.type==L"Microsoft.UI.Xaml.Controls.Grid"||node.type==L"Microsoft.UI.Xaml.Controls.Border"||node.type==L"Microsoft.UI.Xaml.Internal.RootScrollViewer"))return true;
        if(node.name==L"FileExplorerCommandBar"||node.name==L"FileExplorerSecondaryCommandBar")return true;
        if(node.type==L"Microsoft.UI.Xaml.Controls.Grid"||node.type==L"Microsoft.UI.Xaml.Controls.Border"||node.type==L"Microsoft.UI.Xaml.Controls.ScrollViewer"){
            auto parent=node.parent;
            for(int depth=0;depth<18;++depth){auto ancestor=nodes.find(parent);if(ancestor==nodes.end())break;const auto& item=ancestor->second;
                if(Interactive(item.type))break;
                if(item.name==L"HomeViewControlRoot")return true;parent=item.parent;
            }
        }
        if(node.type!=L"Microsoft.UI.Xaml.Controls.Grid")return false;
        if(node.name==L"CommandBarControlRootGrid")return true;
        auto parent=nodes.find(node.parent);if(parent==nodes.end())return false;
        if(node.name==L"LayoutRoot"&&(parent->second.name==L"FileExplorerCommandBar"||parent->second.name==L"FileExplorerSecondaryCommandBar"))return true;
        if(node.name==L"ContentRoot"&&parent->second.name==L"LayoutRoot"){
            auto grandparent=nodes.find(parent->second.parent);
            return grandparent!=nodes.end()&&(grandparent->second.name==L"FileExplorerCommandBar"||grandparent->second.name==L"FileExplorerSecondaryCommandBar");
        }
        return false;
    }
    bool TintTarget(uint64_t handle)const{
        auto found=nodes.find(handle);if(found==nodes.end()||!Target(handle))return false;
        // Custom Control.Background is not necessarily template-bound. Tint
        // the actual renderable Grid exactly once; keep wrappers clear.
        return found->second.type==L"Microsoft.UI.Xaml.Controls.Grid" &&
            (found->second.name==L"HomeViewRootGrid"||found->second.name==L"CommandBarControlRootGrid"||headerRoots.contains(handle));
    }
};
