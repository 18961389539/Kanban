using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using MainAPP.Resources;
using MainAPP.Services;

namespace MainAPP.ViewModels;

/// <summary>设备知识库中的一条资料视图。</summary>
public sealed class AssistantKnowledgeDocView
{
    public required KnowledgeDocumentInfo Document { get; init; }

    public string Title => string.IsNullOrWhiteSpace(Document.Title) ? Document.FileName : Document.Title;

    public string MetaText
    {
        get
        {
            if (Document.PageCount > 0)
            {
                return string.Format(CultureInfo.InvariantCulture, AssistantUiVocabulary.KnowledgeDocMetaFormat,
                    Document.FileName, Document.PageCount, Document.ChunkCount, Document.ImportedAt);
            }

            return string.Format(CultureInfo.InvariantCulture, AssistantUiVocabulary.KnowledgeDocMetaNoPagesFormat,
                Document.FileName, Document.ChunkCount, Document.ImportedAt);
        }
    }
}

/// <summary>设备知识库检索结果的一条命中（带文件名称与页码/章节出处）。</summary>
public sealed class AssistantKnowledgeHitView
{
    public required KnowledgeSearchHit Hit { get; init; }

    public string Title => string.IsNullOrWhiteSpace(Hit.Document.Title) ? Hit.Document.FileName : Hit.Document.Title;

    public string LocationText
    {
        get
        {
            var page = Hit.PageNumber is { } number
                ? string.Format(CultureInfo.InvariantCulture, AssistantUiVocabulary.KnowledgeHitPageFormat, number)
                : "";
            var section = string.IsNullOrWhiteSpace(Hit.Section)
                ? ""
                : string.Format(CultureInfo.InvariantCulture, AssistantUiVocabulary.KnowledgeHitSectionFormat, Hit.Section);
            var parts = new[] { Hit.Document.FileName, page, section }.Where(part => !string.IsNullOrWhiteSpace(part));
            return string.Join(" · ", parts);
        }
    }

    public string Snippet => string.IsNullOrWhiteSpace(Hit.Snippet) ? Hit.Content : Hit.Snippet;

    public double ScorePercent => Math.Clamp(Hit.Score * 100, 0, 100);
}

/// <summary>设备知识库页签：展示已导入的技术资料与维修经验，并支持关键词检索（带出处）。</summary>
public partial class AssistantKnowledgeViewModel : ObservableObject
{
    private readonly KnowledgeBaseService? _knowledge;

    public AssistantKnowledgeViewModel(KnowledgeBaseService? knowledge = null)
    {
        _knowledge = knowledge;
        Refresh();
    }

    public ObservableCollection<AssistantKnowledgeDocView> Documents { get; } = [];

    public ObservableCollection<AssistantKnowledgeHitView> Hits { get; } = [];

    [ObservableProperty]
    private string _searchText = "";

    [ObservableProperty]
    private string _statusText = "";

    [ObservableProperty]
    private bool _isBusy;

    [ObservableProperty]
    private bool _hasSearched;

    public bool IsEmpty => Documents.Count == 0;

    public bool HasDocuments => Documents.Count > 0;

    public bool HasHits => Hits.Count > 0;

    public bool ShowHitsEmpty => HasSearched && !HasHits && !IsBusy;

    public bool CanSearch => !IsBusy && _knowledge != null;

    public string DocCountText => string.Format(CultureInfo.InvariantCulture, AssistantUiVocabulary.KnowledgeDocCountFormat, Documents.Count);

    [RelayCommand(CanExecute = nameof(CanSearch))]
    public void Refresh()
    {
        Documents.Clear();
        if (_knowledge == null)
            return;
        try
        {
            foreach (var doc in _knowledge.List())
            {
                if (doc != null)
                    Documents.Add(new AssistantKnowledgeDocView { Document = doc });
            }
        }
        catch (Exception ex)
        {
            StatusText = string.Format(CultureInfo.InvariantCulture, AssistantUiVocabulary.KnowledgeLoadFailed, ex.Message);
        }

        OnPropertyChanged(nameof(IsEmpty));
        OnPropertyChanged(nameof(HasDocuments));
        OnPropertyChanged(nameof(DocCountText));
    }

    [RelayCommand(CanExecute = nameof(CanSearch))]
    private async Task SearchAsync()
    {
        if (_knowledge == null || IsBusy)
            return;
        var query = (SearchText ?? "").Trim();
        if (query.Length > KnowledgeBaseService.MaxQueryLength)
        {
            StatusText = string.Format(CultureInfo.InvariantCulture,
                AssistantUiVocabulary.KnowledgeQueryTooLong, KnowledgeBaseService.MaxQueryLength);
            return;
        }

        Hits.Clear();
        HasSearched = false;
        if (query.Length == 0)
        {
            StatusText = AssistantUiVocabulary.KnowledgeSearchPrompt;
            return;
        }

        IsBusy = true;
        StatusText = "";
        try
        {
            var result = await Task.Run(() => _knowledge.Search(
                new KnowledgeSearchRequest(query, Limit: KnowledgeBaseService.DefaultLimit * 4))).ConfigureAwait(true);
            foreach (var hit in result.Hits)
                Hits.Add(new AssistantKnowledgeHitView { Hit = hit });
            HasSearched = true;
        }
        catch (Exception ex)
        {
            StatusText = string.Format(CultureInfo.InvariantCulture, AssistantUiVocabulary.KnowledgeSearchFailed, ex.Message);
        }
        finally
        {
            IsBusy = false;
            OnPropertyChanged(nameof(HasHits));
            OnPropertyChanged(nameof(ShowHitsEmpty));
            SearchCommand.NotifyCanExecuteChanged();
            RefreshCommand.NotifyCanExecuteChanged();
        }
    }

    partial void OnIsBusyChanged(bool value)
    {
        OnPropertyChanged(nameof(CanSearch));
        SearchCommand.NotifyCanExecuteChanged();
        RefreshCommand.NotifyCanExecuteChanged();
    }

    partial void OnHasSearchedChanged(bool value) => OnPropertyChanged(nameof(ShowHitsEmpty));
}
