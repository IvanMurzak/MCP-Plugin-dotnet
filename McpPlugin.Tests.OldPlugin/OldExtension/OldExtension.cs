/*
┌────────────────────────────────────────────────────────────────────────┐
│  Author: Ivan Murzak (https://github.com/IvanMurzak)                   │
│  Repository: GitHub (https://github.com/IvanMurzak/MCP-Plugin-dotnet)  │
│  Copyright (c) 2025 Ivan Murzak                                        │
│  Licensed under the Apache License, Version 2.0.                       │
│  See the LICENSE file in the project root for more information.        │
└────────────────────────────────────────────────────────────────────────┘
*/

namespace OldExtension
{
    public class ExtendedConverter : Old.MoneyConverter { }
    public class ExtendedNested : Old.RicherMoneyConverter.Nested { }
    public class Derived : ExtendedConverter { public class Nested { } }
    public class Fine : Old.Money { }
}
