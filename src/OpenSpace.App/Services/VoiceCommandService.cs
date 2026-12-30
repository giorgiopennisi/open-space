using System.Text.RegularExpressions;
using Windows.Globalization;
using Windows.Media.SpeechRecognition;

namespace OpenSpace.App.Services;

/// <summary>
/// Windows speech dictation service supporting task launch, live corrections while the agent runs,
/// and immediate voice stop keywords (Italian &amp; English).
/// </summary>
public sealed partial class VoiceCommandService : IAsyncDisposable
{
    private SpeechRecognizer? _recognizer;
    private bool _isListening;

    public bool IsListening => _isListening;
    public event EventHandler<string>? HypothesisReceived;
    public event EventHandler<string>? PhraseRecognized;
    public event EventHandler<string>? ErrorOccurred;
    public event EventHandler? ListeningEnded;

    public static bool IsStopCommand(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
            return false;
        return StopKeywordRegex().IsMatch(text.Trim());
    }

    public async Task<bool> StartListeningAsync(string languageCode, CancellationToken ct = default)
    {
        if (_isListening)
            return true;
        if (_recognizer is not null)
            await StopListeningAsync().ConfigureAwait(false);

        try
        {
            var tag = string.Equals(languageCode, "en", StringComparison.OrdinalIgnoreCase) ? "en-US" : "it-IT";
            Language? lang = null;
            foreach (var supported in SpeechRecognizer.SupportedTopicLanguages)
            {
                if (supported.LanguageTag.StartsWith(languageCode, StringComparison.OrdinalIgnoreCase))
                {
                    lang = supported;
                    break;
                }
            }

            _recognizer = lang is not null ? new SpeechRecognizer(lang) : new SpeechRecognizer(new Language(tag));
            _recognizer.Constraints.Add(new SpeechRecognitionTopicConstraint(SpeechRecognitionScenario.Dictation, "dictation"));
            var compile = await _recognizer.CompileConstraintsAsync().AsTask(ct).ConfigureAwait(false);
            if (compile.Status != SpeechRecognitionResultStatus.Success)
            {
                ErrorOccurred?.Invoke(this, $"Speech compile failed: {compile.Status}");
                await StopListeningAsync().ConfigureAwait(false);
                return false;
            }

            _recognizer.HypothesisGenerated += OnHypothesis;
            _recognizer.ContinuousRecognitionSession.ResultGenerated += OnResultGenerated;
            _recognizer.ContinuousRecognitionSession.Completed += OnCompleted;

            await _recognizer.ContinuousRecognitionSession.StartAsync().AsTask(ct).ConfigureAwait(false);
            _isListening = true;
            return true;
        }
        catch (Exception ex)
        {
            if (!ct.IsCancellationRequested)
                ErrorOccurred?.Invoke(this, ex.Message);
            await StopListeningAsync().ConfigureAwait(false);
            return false;
        }
    }

    public async Task StopListeningAsync()
    {
        _isListening = false;
        var recognizer = Interlocked.Exchange(ref _recognizer, null);
        if (recognizer is null)
            return;

        try
        {
            recognizer.HypothesisGenerated -= OnHypothesis;
            recognizer.ContinuousRecognitionSession.ResultGenerated -= OnResultGenerated;
            recognizer.ContinuousRecognitionSession.Completed -= OnCompleted;
            await recognizer.ContinuousRecognitionSession.StopAsync().AsTask().ConfigureAwait(false);
        }
        catch
        {
        }
        finally
        {
            recognizer.Dispose();
        }
    }

    private void OnHypothesis(SpeechRecognizer sender, SpeechRecognitionHypothesisGeneratedEventArgs args)
    {
        var text = args.Hypothesis?.Text;
        if (!string.IsNullOrWhiteSpace(text))
            HypothesisReceived?.Invoke(this, text);
    }

    private void OnResultGenerated(SpeechContinuousRecognitionSession sender, SpeechContinuousRecognitionResultGeneratedEventArgs args)
    {
        var text = args.Result?.Text?.Trim();
        if (!string.IsNullOrWhiteSpace(text))
            PhraseRecognized?.Invoke(this, text);
    }

    private void OnCompleted(SpeechContinuousRecognitionSession sender, SpeechContinuousRecognitionCompletedEventArgs args)
    {
        _isListening = false;
        ListeningEnded?.Invoke(this, EventArgs.Empty);
    }

    public async ValueTask DisposeAsync() => await StopListeningAsync().ConfigureAwait(false);

    [GeneratedRegex(@"^(stop|ferma|fermati|arresta|basta|cancel|annulla|halt|abort)(\s+now|\s+subito|\s+tutto)?[.!?]*$", RegexOptions.IgnoreCase)]
    private static partial Regex StopKeywordRegex();
}
