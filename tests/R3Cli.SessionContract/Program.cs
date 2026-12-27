using static ContractCases;

(string Name, Action Run)[] cases =
[
    ("Reserved handles and retained views", ReservedHandlesAndRetainedViews),
    ("Views inside sections", ViewsInsideSections),
    ("Discarding and removing descendants", DiscardingAndRemovingDescendants),
    ("Closing freezes a subtree", ClosingFreezesSubtree),
    ("Duplicate placement and cycles fail atomically", DuplicatePlacementAndCycles),
    ("Nested scopes and handle ownership", NestedScopesAndHandleOwnership),
    ("Concurrent placement has one winner", ConcurrentPlacementHasOneWinner),
    ("A failed write leaves the View available", FailedWriteLeavesViewAvailable),
    ("Environment configuration requires opt-in and reloads the file", EnvironmentConfigurationIsExplicitAndFresh),
    ("Equivalent TOML table forms preserve configuration", ConfigurationAcceptsEquivalentTomlTables),
    ("TOML diagnostics and setting errors retain their location", ConfigurationPreservesTomlAndSettingErrors),
    ("Theme selection from the host background", ThemeMatchesHostBackground),
    ("Every built-in theme matches its reference background", ThemeMatchesEachCatalogueReference),
    ("Neutral theme for missing or unsuitable background", NeutralThemeForUnavailableOrUnsuitableBackground),
    ("Explicit theme, token override and invalid RGB", ExplicitThemeAndTokenOverrideTakePrecedence),
    ("Task completion replaces its spinner and keeps progress", TaskCompletionReplacesSpinnerAndKeepsProgress),
    ("Stage tasks share their mounted lifetime and final state", TaskStagesShareTheirMountedLifetimeAndFinalState),
    ("Stages expose individually mounted views", StagesExposeIndividuallyMountedViews),
    ("Bound factories follow state and keep presentation roles", BoundFactoriesFollowStateAndKeepPresentationRoles),
    ("Bound JSON captures without subscribing", BoundJsonCapturesCurrentValueWithoutSubscribing),
    ("Closed bound views remain frozen during parent repaint", ClosingBoundViewsFreezesContentWhenParentRepaints),
    ("Bindings can be reused across sessions", ReusingBindingAcrossSessionsPreservesIndependentLifetimes),
    ("Removal, replacement and disposal detach bindings", RemovalAndReplacementDetachBoundContent),
    ("Bound table cells capture and refresh the current state", BoundTableCellsUseCurrentStateWithoutRepeatingColumnPresentation),
    ("Inline groups share the surrounding flow", InlineGroupsShareTheSurroundingFlow),
    ("Bound inline cells follow the view lifetime", BoundInlineCellsFollowTheirViewLifetime),
    ("Help configures and selects sections without changing the source", HelpConfigureAndSelectionPreservePageContracts),
    ("Canonical API keeps composition open and hides transport", CanonicalSurfaceKeepsCompositionOpen),
    ("Structured primitive and tagged values round-trip exactly", StructuredPlainTaggedValuesRoundTripExactly),
    ("Schemas reject mistypes and require local resolution", StructuredSchemaRejectsMistypesAndRequiresLocalResolution),
    ("Structured variants select their declared case", StructuredVariantsSelectOnlyTheDeclaredCase),
    ("Structured tables retain original and hidden fields", StructuredTableRetainsOriginalRowsAndHiddenFields),
    ("Structured trees preserve node fields and child order", StructuredTreePreservesNodeFieldsAndChildOrder),
];

var failures = 0;
foreach (var (name, run) in cases)
{
    try
    {
        run();
        Console.WriteLine($"PASS {name}");
    }
    catch (Exception exception)
    {
        failures++;
        Console.Error.WriteLine($"FAIL {name}{Environment.NewLine}{exception}");
    }
}

Console.WriteLine($"{cases.Length - failures}/{cases.Length} session contracts passed");
return failures == 0 ? 0 : 1;
