namespace Libert.Content;

/// <summary>
/// Categories a content entry can belong to, as listed by ARCH-001 §11:
/// era rules, items, appearances, skills, traits, jobs, diseases, events,
/// buildings, activities, habits and simulation parameters. An unknown category
/// string in a document is refused, never silently mapped.
/// </summary>
public enum ContentCategory : byte
{
    Era,
    Item,
    Appearance,
    Skill,
    Trait,
    Job,
    Disease,
    Event,
    Building,
    Activity,
    Simulation,
    Habit,
}
