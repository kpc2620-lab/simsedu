namespace MANAGERMENT_STUDENT_SIMS.Models;

public sealed record AppMenuItem(
    string Group,
    string Text,
    string IconSvg,
    string Area,
    string Controller,
    string Action,
    IReadOnlySet<string> Roles);
