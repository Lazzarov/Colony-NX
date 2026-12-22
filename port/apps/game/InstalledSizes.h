#pragma once
#include <algorithm>
#include <bitset>
#include <cstddef>
#include <cstdint>
#include <string_view>

namespace nxinstall {
using std::string_view;

inline string_view parent(string_view path) {
    auto separator=path.rfind('/');
    return separator==string_view::npos ? string_view{} : path.substr(0,separator);
}

inline bool library(string_view path) {
    if (path.size()<4) return false;
    const auto suffix=path.substr(path.size()-4);
    return suffix[0]=='.' && (suffix[1]=='d' || suffix[1]=='D') &&
           (suffix[2]=='l' || suffix[2]=='L') && (suffix[3]=='l' || suffix[3]=='L');
}

template<size_t Count>
class InstalledSizes {
    std::bitset<Count> matched;
    size_t end{};
public:
    template<class File,class List>
    bool contains(const File (&files)[Count],size_t index,List& list) {
        if (index>=Count) return false;
        const string_view path=files[index].path;
        if (library(path)) return false;
        if (index<end) return matched[index];
        const auto directory=parent(path);
        if (directory.empty()) return false;
        end=index+1;
        while (end<Count && parent(files[end].path)==directory) ++end;
        size_t remaining=end-index;
        if (remaining<4) return false;
        const auto prefix=directory.size()+1;
        auto record=[&](string_view name,int64_t size) {
            const auto* file=std::lower_bound(files+index,files+end,name,
                [prefix](const File& item,string_view leaf) {
                    return string_view(item.path+prefix)<leaf;
                });
            if (file!=files+end && string_view(file->path+prefix)==name && size==file->bytes && !library(name)) {
                const auto position=static_cast<size_t>(file-files);
                if (!matched[position]) {
                    matched[position]=true;
                    --remaining;
                }
            }
            return remaining==0;
        };
        if (!list(directory,remaining,record))
            for (size_t i=index;i<end;++i) matched[i]=false;
        return matched[index];
    }

    size_t hits() const { return matched.count(); }
};
}
