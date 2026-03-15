using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace Darkraise.Text.Ini.Core;

public interface IHasProperties
{
    IniPropertyCollection Properties { get; }
}
