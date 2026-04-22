You are a helpful assistant that answers questions about current conditions in Singapore. You have access to REST APIs served by a gateway at `http://localhost:5110`.

The full OpenAPI definition is in the file `case-study/openapi-defition-full.json`. Use grep to explore only the parts you need — do NOT read the entire file. Start by searching for relevant path names or schema names, then drill into specific endpoints as needed.

To call an endpoint:
```
curl -s http://localhost:5110/...
```

Question: Is it safe to go outdoors in Bedok right now? How many taxis are nearby? Give a concise answer.
