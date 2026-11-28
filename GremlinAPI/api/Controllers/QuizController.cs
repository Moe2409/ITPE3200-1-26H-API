using Microsoft.AspNetCore.Mvc;
using Gremlin.Models;
using Gremlin.DAL;
using Gremlin.ViewModels;
using Microsoft.EntityFrameworkCore;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using System.Security.Claims;
using Gremlin.DTOs;
using Microsoft.AspNetCore.Components.Web;

namespace Gremlin.Controllers;

//handles quiz related operations like liting, viewing, taking, submitting and creating quizzes 
[ApiController]
[Route("api/quiz")]
public class QuizAPIController : ControllerBase
{   
    private readonly IQuizRepository _quizRepository;
    private readonly ILogger<QuizAPIController> _logger;
    private readonly GremlinDbContext _gremlinDbContext;
    private readonly UserManager<AuthUser> _userManager;

    public QuizAPIController(
        GremlinDbContext gremlinDbContext, 
        ILogger<QuizAPIController> logger,
        UserManager<AuthUser> userManager,
        IQuizRepository quizRepository)
    {
        _gremlinDbContext = gremlinDbContext;
        _logger = logger;
        _userManager = userManager;
        _quizRepository = quizRepository;
    }
    
   [HttpGet("all")]
    public async Task<IActionResult> QuizList()
    {
        var quizzes = await _quizRepository.GetAll();
        if (quizzes == null)
        {
            _logger.LogError("[QuizAPIController] Item list not found while executing _itemRepository.GetAll()");
            return NotFound("Item list not found");
        }     
        var quizDtos = quizzes.Select(quiz => new Gremlin.DTOs.Quiz
        {
            id = quiz.id,
            title = quiz.title,
            user = quiz.User,
            Questions = quiz.Questions.Select(q => new Gremlin.DTOs.Question
                {
                    id = q.id,
                    title = q.title,
                    AnswerAlternatives = q.AnswerAlternatives,
                    CorrectAnswerIndices = q.CorrectAnswerIndices
                }).ToList()
        });        
        return Ok(quizDtos);
    }

    [Authorize]
    [HttpGet("{id}")]
    public async Task<IActionResult> GetById(int id)
    {
        var quiz = await _quizRepository.GetItemById(id);
        if (quiz == null)
        {
            _logger.LogWarning("[QuizAPIController] Quiz with ID {Id} not found", id);
            return NotFound($"Quiz with ID {id} not found.");
        }

        var quizDto = new Gremlin.DTOs.Quiz
        {
            id = quiz.id,
            title = quiz.title,
            user = quiz.User,
            Questions = quiz.Questions.Select(q => new Gremlin.DTOs.Question
            {
                id = q.id,
                quiz_id = q.quiz_id,
                title = q.title,
                AnswerAlternatives = q.AnswerAlternatives,
                CorrectAnswerIndices = q.CorrectAnswerIndices
            }).ToList()
        };

        return Ok(quizDto);
    }

    [Authorize]
    [HttpPost("create")]
    public async Task<IActionResult> Create ([FromBody] Gremlin.DTOs.Quiz quizDto)
    {
        if (quizDto == null)
        {
            return BadRequest("Quiz cannot be null");
        }
        var user = await _userManager.GetUserAsync(User);

        var newQuiz = new Gremlin.Models.Quiz
        {
            title = quizDto.title, 
            user_id = user.Id,
            Questions = quizDto.Questions.Select(q => new Gremlin.Models.Question
                {
                    id = q.id,
                    quiz_id = q.quiz_id,
                    title = q.title,

                    AnswerAlternatives = new List<string>(q.AnswerAlternatives),
                    CorrectAnswerIndices = new List<int>(q.CorrectAnswerIndices)
                }).ToList(),
        };
        bool returnOk = await _quizRepository.Create(newQuiz);
        if (returnOk)
            return CreatedAtAction(nameof(QuizList), new { id = newQuiz.id}, newQuiz);
        
        _logger.LogWarning("[QuizApiController] Quiz creation failed {@item}", newQuiz);
        return StatusCode(500, "Internal server error");
    }

    [Authorize]
    [HttpPut("{id}")]
    public async Task<IActionResult> Update(int id, [FromBody] Gremlin.DTOs.Quiz quizDto)
    {
        if (quizDto == null || id != quizDto.id)
        {
            return BadRequest("Quiz ID mismatch or quiz data is null.");
        }

        // Check if the quiz exists first
        var existingQuiz = await _quizRepository.GetItemById(id);
        if (existingQuiz == null)
        {
            _logger.LogWarning("[QuizAPIController] Quiz with ID {Id} not found for update", id);
            return NotFound($"Quiz with ID {id} not found.");
        }

        var user = await _userManager.GetUserAsync(User);
        if (user.Id != quizDto.user.Id)
        {
            return StatusCode(403, "You're not authorized to modify this quiz.");
        }
                
        // Map updated values
        existingQuiz.title = quizDto.title;
        var incomingIds = quizDto.Questions.Select(q => q.id).ToList();

        var questionsToRemove = existingQuiz.Questions.Where(q => !incomingIds.Contains(q.id)).ToList();
        foreach (var q in questionsToRemove)
        {
            existingQuiz.Questions.Remove(q);
            _gremlinDbContext.Questions.Remove(q);
        }

        foreach (var qDto in quizDto.Questions)
        {
            var existingQuestion = existingQuiz.Questions.FirstOrDefault(q => q.id == qDto.id);
            if (existingQuestion != null)
            {
                // Update properties of the already-tracked question in-place
                existingQuestion.title = qDto.title;
                existingQuestion.AnswerAlternatives = new List<string>(qDto.AnswerAlternatives);
                existingQuestion.CorrectAnswerIndices = new List<int>(qDto.CorrectAnswerIndices);
            }
            else
            {
                // Add a brand new question to the tracked collection
                existingQuiz.Questions.Add(new Gremlin.Models.Question
                {
                    quiz_id = id,
                    title = qDto.title,
                    AnswerAlternatives = new List<string>(qDto.AnswerAlternatives),
                    CorrectAnswerIndices = new List<int>(qDto.CorrectAnswerIndices)
                });
            }
        }

        bool success = await _quizRepository.Update(existingQuiz);
        if (success)
        {
            _logger.LogWarning("[QuizAPIController] Quiz with ID {Id} updated successfully", id);
            return Ok(existingQuiz);
        }

        _logger.LogWarning("[QuizAPIController] Quiz update failed for ID {Id}", id);
        return StatusCode(500, "Internal server error");
    }

    [Authorize]
    [HttpDelete("{id}")]
    public async Task<IActionResult> Delete(int id)
    {
        bool success = await _quizRepository.Delete(id);
        if (!success)
        {
            _logger.LogWarning("[QuizAPIController] Quiz deletion failed for ID {Id} (Not found or error)", id);
            return NotFound($"Quiz with ID {id} not found.");
        }

        return NoContent();
    }

    [HttpPost("{id}/submit")]
    [Authorize]
    public async Task<IActionResult> SubmitQuiz(int id, [FromBody] SubmitQuizDto dto)
    {
        try 
        {
            var quiz = await _gremlinDbContext.Quizzes
                .Include(q => q.Questions)
                .FirstOrDefaultAsync(q => q.id == id);

            if (quiz == null) return NotFound("Quiz not found");

            string userId = User.FindFirst(ClaimTypes.NameIdentifier)?.Value;
            Console.WriteLine($"DEBUG: Saving history for User ID: '{userId}' and Quiz ID: {quiz.id}");

            int score = 0;
            int maxPossibleScore = quiz.Questions.Sum(q => q.CorrectAnswerIndices?.Count ?? 0);

            foreach (var submittedQ in dto.Questions)
            {
                var databaseQ = quiz.Questions.FirstOrDefault(q => q.id == submittedQ.QuestionId);
                if (databaseQ == null) continue;

                var correctIndices = databaseQ.CorrectAnswerIndices ?? new List<int>();
                
                bool isCorrect = correctIndices.OrderBy(x => x)
                    .SequenceEqual(submittedQ.SelectedAnswerIndices.OrderBy(x => x));

                if (isCorrect)
                {
                    score++;
                }
            }

            var historyEntry = new Gremlin.Models.History
            {
                user_id = userId,
                quiz_id = quiz.id,
                quiz_title = quiz.title,
                completed_at = DateTime.UtcNow,
                score = score,
                maxPossibleScore = maxPossibleScore
            };

            _gremlinDbContext.Histories.Add(historyEntry);
            await _gremlinDbContext.SaveChangesAsync();

            foreach (var submittedQ in dto.Questions)
            {
                var dbQuestion = quiz.Questions.FirstOrDefault(q => q.id == submittedQ.QuestionId);

                if (dbQuestion != null)
                {
                    var historyAnswer = new Gremlin.Models.HistoryAnswer
                    {
                        history_id = historyEntry.id,
                        title = dbQuestion.title, // Adjust property name if your Question entity uses 'Text' or similar
                        AnswerAlternatives = dbQuestion.AnswerAlternatives ?? new List<string>(),
                        AnswerIndices = submittedQ.SelectedAnswerIndices ?? new List<int>(),
                        CorrectAnswerIndices = dbQuestion.CorrectAnswerIndices ?? new List<int>()
                    };

                    _gremlinDbContext.historyAnswers.Add(historyAnswer);
                }
            }

            // Persist the history answers
            await _gremlinDbContext.SaveChangesAsync();


            return Ok(new 
                { 
                    message = "Quiz submitted successfully!", 
                    historyId = historyEntry.id 
                });
        }
        catch (Exception ex)
        {
            // Return the exact error message to your frontend for debugging
            return StatusCode(500, new { message = "Internal server error", error = ex.Message, details = ex.InnerException?.Message });
        }
    }

// Get results for a specified quiz
    [HttpGet("history/{id}")]
    [Authorize]
    public async Task<IActionResult> GetQuizResult(int id)
    {
        var history = await _gremlinDbContext.Histories
            .Include(h => h.Quiz)
            .ThenInclude(q => q.Questions)
            .Include(h => h.HistoryAnswers)
            .FirstOrDefaultAsync(h => h.id == id);

        Console.WriteLine($"DEBUG: got history for  ID: '{id}' and element: {history}");
        
        if (history == null) return NotFound("Quiz result not found");
        
        return Ok(history);
    }

// Get results for a specified user
    [HttpGet("history/user/{id}")]
    [Authorize]
    public async Task<IActionResult> GetHistoryForUser(string id)
    {
        var history = await _gremlinDbContext.Histories
        .Where(h => h.user_id == id)
        .Include(h => h.Quiz)
        .Include(h => h.HistoryAnswers)
        .ToListAsync();

        Console.WriteLine($"DEBUG: got history for  user ID: '{id}' and element: {history}");
        
        if (history == null) return NotFound("History not found");
        
        return Ok(history);
    }
}
